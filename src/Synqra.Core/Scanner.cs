using System.Text;
using System.Text.RegularExpressions;

namespace Synqra.Core;

/// <summary>
/// Include/exclude filters. Patterns use wildcards (* ? **).
/// A pattern without a slash matches a file or folder name anywhere ("*.bak", "node_modules").
/// A pattern with a slash matches the path from the job root ("Projects/*/bin", "Photos/**/*.raw").
/// A trailing slash means folders only ("cache/").
/// </summary>
public class FileFilter
{
    public const string MetaFolder = ".synqra";
    /// <summary>History folder name used before the app was renamed; still skipped so old history is never synced.</summary>
    public const string LegacyMetaFolder = ".syncforge";
    public const string TempSuffix = ".sftmp";

    record Pattern(Regex Re, bool FullPath, bool DirOnly);

    readonly List<Pattern> _inc, _exc;
    readonly long _min, _max;
    readonly DateTime? _olderCutoff;
    readonly FileAttributes _skipAttrs;
    public LinkMode Links { get; }

    /// <summary>True if a file or folder with these attributes is left out (hidden / system / temporary options).</summary>
    public bool ExcludeAttributes(FileAttributes a) => (a & _skipAttrs) != 0;

    public FileFilter(SyncJob job)
    {
        _inc = job.Include.Where(s => !string.IsNullOrWhiteSpace(s)).Select(Parse).ToList();
        _exc = job.Exclude.Where(s => !string.IsNullOrWhiteSpace(s)).Select(Parse).ToList();
        _min = job.MinSizeKB * 1024;
        _max = job.MaxSizeKB * 1024;
        if (job.SkipOlderThanDays > 0) _olderCutoff = DateTime.UtcNow.AddDays(-job.SkipOlderThanDays);
        if (job.ExcludeHidden) _skipAttrs |= FileAttributes.Hidden;
        if (job.ExcludeSystem) _skipAttrs |= FileAttributes.System;
        if (job.ExcludeTemporary) _skipAttrs |= FileAttributes.Temporary;
        Links = job.Links;
    }

    static Pattern Parse(string g)
    {
        g = g.Trim().Replace('\\', '/');
        bool dirOnly = g.EndsWith("/");
        g = g.TrimEnd('/');
        bool full = g.Contains('/');
        g = g.TrimStart('/');
        var sb = new StringBuilder("^");
        for (int i = 0; i < g.Length; i++)
        {
            char c = g[i];
            if (c == '*')
            {
                if (i + 1 < g.Length && g[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < g.Length && g[i + 1] == '/') { i++; sb.Append("(?:.*/)?"); }
                    else sb.Append(".*");
                }
                else sb.Append("[^/]*");
            }
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(Regex.Escape(c.ToString()));
        }
        sb.Append('$');
        return new Pattern(new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), full, dirOnly);
    }

    static bool Match(Pattern p, string relSlash, string name) => p.FullPath ? p.Re.IsMatch(relSlash) : p.Re.IsMatch(name);

    public bool ExcludeDir(string rel, string name)
    {
        if (name.Equals(MetaFolder, StringComparison.OrdinalIgnoreCase) || name.Equals(LegacyMetaFolder, StringComparison.OrdinalIgnoreCase)) return true;
        var rs = rel.Replace('\\', '/');
        return _exc.Any(p => Match(p, rs, name));
    }

    public bool IncludeFile(string rel, string name, long size, DateTime mtimeUtc)
    {
        if (name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase)) return false;
        var rs = rel.Replace('\\', '/');
        if (_exc.Any(p => !p.DirOnly && Match(p, rs, name))) return false;
        var incFiles = _inc.Where(p => !p.DirOnly).ToList();
        if (incFiles.Count > 0 && !incFiles.Any(p => Match(p, rs, name))) return false;
        if (_min > 0 && size < _min) return false;
        if (_max > 0 && size > _max) return false;
        if (_olderCutoff.HasValue && mtimeUtc < _olderCutoff.Value) return false;
        return true;
    }
}

public class ScanResult
{
    public string Root { get; set; }
    public Dictionary<string, FileEntry> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Folders that could not be read. Nothing inside them is ever deleted, on either side.</summary>
    public List<string> FailedDirs { get; } = new();
    public List<string> Errors { get; } = new();
    public int FileCount => Entries.Values.Count(e => !e.IsDir);

    public bool IsUnderFailed(string rel)
    {
        foreach (var f in FailedDirs)
        {
            if (f.Length == 0) return true;
            if (rel.Equals(f, StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}

public static class Scanner
{
    public static ScanResult Scan(string root, FileFilter filter, CancellationToken ct, Action<int> progress = null)
    {
        var res = new ScanResult { Root = root };
        var stack = new Stack<(DirectoryInfo dir, string rel)>();
        stack.Push((new DirectoryInfo(root), ""));
        int count = 0;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) };
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, rel) = stack.Pop();
            IEnumerable<FileSystemInfo> items;
            try { items = dir.EnumerateFileSystemInfos().ToList(); }
            catch (Exception ex)
            {
                res.FailedDirs.Add(rel);
                res.Errors.Add($"Cannot read folder '{(rel == "" ? root : rel)}': {ex.Message}");
                continue;
            }
            foreach (var info in items)
            {
                try
                {
                    var attrs = info.Attributes;
                    if (filter.ExcludeAttributes(attrs)) continue;
                    if (attrs.HasFlag(FileAttributes.ReparsePoint))
                    {
                        // Symbolic links and junctions: skip them all, copy linked files only (the default), or follow folder links too.
                        if (filter.Links == LinkMode.Skip) continue;
                        if (info is DirectoryInfo link)
                        {
                            if (filter.Links != LinkMode.Follow) continue;
                            string target;
                            try { target = link.ResolveLinkTarget(true)?.FullName ?? link.FullName; } catch { continue; }
                            if (!visited.Add(Path.TrimEndingDirectorySeparator(target))) continue; // a loop
                        }
                    }
                    var childRel = rel.Length == 0 ? info.Name : rel + "\\" + info.Name;
                    if (info is DirectoryInfo di)
                    {
                        if (filter.ExcludeDir(childRel, di.Name)) continue;
                        res.Entries[childRel] = new FileEntry { Rel = childRel, IsDir = true, Mtime = di.LastWriteTimeUtc.Ticks };
                        stack.Push((di, childRel));
                    }
                    else if (info is FileInfo fi)
                    {
                        long len = fi.Length;
                        if (attrs.HasFlag(FileAttributes.ReparsePoint))
                        {
                            try { if (fi.ResolveLinkTarget(true) is FileInfo t && t.Exists) len = t.Length; else continue; } catch { continue; }
                        }
                        if (!filter.IncludeFile(childRel, fi.Name, len, fi.LastWriteTimeUtc)) continue;
                        res.Entries[childRel] = new FileEntry { Rel = childRel, Size = len, Mtime = fi.LastWriteTimeUtc.Ticks };
                    }
                    if (++count % 500 == 0) progress?.Invoke(count);
                }
                catch (Exception ex) { res.Errors.Add($"Cannot read '{info.FullName}': {ex.Message}"); }
            }
        }
        progress?.Invoke(count);
        return res;
    }

    /// <summary>"Exclude empty folders": drop folders that hold no files on either side.</summary>
    public static void PruneEmptyFolders(ScanResult a, ScanResult b)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in a.Entries.Values.Concat(b.Entries.Values))
        {
            if (e.IsDir) continue;
            var r = e.Rel;
            for (int i = r.LastIndexOf('\\'); i > 0; i = r.LastIndexOf('\\', i - 1))
                if (!keep.Add(r[..i])) break;
        }
        foreach (var s in new[] { a, b })
            foreach (var k in s.Entries.Where(x => x.Value.IsDir && !keep.Contains(x.Key)).Select(x => x.Key).ToList())
                s.Entries.Remove(k);
    }
}
