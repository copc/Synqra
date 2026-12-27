using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Synqra.Core;

/// <summary>One side of a job: a local/network folder, or a cloud location such as "gdrive:Documents".</summary>
public interface IBackend
{
    /// <summary>Local full path, or "remote:path".</summary>
    string Root { get; }
    bool IsLocal { get; }
    bool Exists();
    void CreateRoot();
    ScanResult Scan(FileFilter filter, CancellationToken ct, Action<int> progress);
    bool FileExists(string rel);
    void DeleteFile(string rel);
    void MoveFile(string fromRel, string toRel);
    void MakeDir(string rel);
    /// <summary>Removes a folder only if it is empty; throws IOException otherwise.</summary>
    void RemoveEmptyDir(string rel);
    /// <summary>Moves a file into .synqra/history/&lt;session&gt;/ so it can be restored later.</summary>
    void ArchiveFile(string rel, string session);
    List<HistoryItem> ListHistory(string side);
    void RestoreHistory(HistoryItem item);
    void CopyHistoryTo(HistoryItem item, string localTargetPath);
    int PurgeHistory(int keepDays);
}

public static class Backends
{
    // "name:" or "name:path", where name is 2+ characters (a single letter would be a drive like C:).
    static readonly Regex CloudSpec = new(@"^[\w\-\. ]{2,}:(?![\\])", RegexOptions.CultureInvariant);

    public static bool IsCloud(string spec) => !string.IsNullOrWhiteSpace(spec) && !spec.StartsWith("[") && !spec.StartsWith(@"\\") && CloudSpec.IsMatch(spec.Trim());

    public static string RemoteName(string spec) => spec.Trim().Split(':')[0];

    public static IBackend Create(string resolved) => IsCloud(resolved) ? new CloudBackend(resolved.Trim()) : new LocalBackend(resolved);

    /// <summary>Resolves a job path ([LABEL]\x, %ENV%, remote:path) into a backend, or null if it can't be found right now.</summary>
    public static IBackend FromJobPath(string jobPath)
    {
        var r = PathResolver.Resolve(jobPath);
        return r == null ? null : Create(r);
    }
}

// ───────────────────────────── Local / network folders ─────────────────────────────

public sealed class LocalBackend : IBackend
{
    public string Root { get; }
    public bool IsLocal => true;
    public LocalBackend(string root) { Root = Path.TrimEndingDirectorySeparator(root); if (Root.EndsWith(":")) Root += "\\"; }

    string Full(string rel) => Path.Combine(Root, rel);
    public bool Exists() => Directory.Exists(Root);
    public void CreateRoot() => Directory.CreateDirectory(Root);
    public ScanResult Scan(FileFilter f, CancellationToken ct, Action<int> p) => Scanner.Scan(Root, f, ct, p);
    public bool FileExists(string rel) => File.Exists(Full(rel));

    static void ClearReadOnly(string full)
    {
        var a = File.GetAttributes(full);
        if (a.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(full, a & ~FileAttributes.ReadOnly);
    }

    public void DeleteFile(string rel)
    {
        var f = Full(rel);
        if (!File.Exists(f)) return;
        ClearReadOnly(f);
        File.Delete(f);
    }

    public void MoveFile(string fromRel, string toRel)
    {
        var from = Full(fromRel); var to = Full(toRel);
        if (!File.Exists(from)) throw new FileNotFoundException("Source file disappeared", from);
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        File.Move(from, to);
    }

    public void MakeDir(string rel) => Directory.CreateDirectory(Full(rel));

    public void RemoveEmptyDir(string rel)
    {
        var full = Full(rel);
        if (!Directory.Exists(full)) return;
        if (Directory.EnumerateFileSystemEntries(full).Any()) throw new IOException("Folder is not empty (it has new or filtered files); left in place");
        Directory.Delete(full);
    }

    public void ArchiveFile(string rel, string session)
    {
        var f = Full(rel);
        if (!File.Exists(f)) return;
        ClearReadOnly(f);
        HistoryStore.Archive(Root, rel, session);
    }

    public List<HistoryItem> ListHistory(string side) => HistoryStore.List(side, Root);
    public void RestoreHistory(HistoryItem item) => HistoryStore.Restore(item);
    public void CopyHistoryTo(HistoryItem item, string target) => HistoryStore.Restore(item, target);
    public int PurgeHistory(int keepDays) => HistoryStore.Purge(Root, keepDays);
}

// ───────────────────────────── Cloud (via rclone) ─────────────────────────────

public sealed class CloudBackend : IBackend
{
    public string Root { get; }
    public bool IsLocal => false;
    const string HistoryRoot = ".synqra/history";

    public CloudBackend(string spec) { Root = spec.TrimEnd('/', '\\'); if (!Root.Contains(':')) Root += ":"; }

    static string R(string rel) => rel.Replace('\\', '/');

    public bool Exists()
    {
        try { Rclone.Call("operations/list", new { fs = Root, remote = "", opt = new { dirsOnly = true, noModTime = true, noMimeType = true } }); return true; }
        catch (IOException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)) { return false; }
    }

    public void CreateRoot() => Rclone.Call("operations/mkdir", new { fs = Root, remote = "" });

    public ScanResult Scan(FileFilter filter, CancellationToken ct, Action<int> progress)
    {
        var res = new ScanResult { Root = Root };
        var list = Rclone.Call("operations/list", new { fs = Root, remote = "", opt = new { recurse = true, noMimeType = true }, _config = new { UseListR = true } }, ct)["list"]?.AsArray();
        if (list == null) return res;
        var dirExcluded = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool AncestorExcluded(string rel)
        {
            int i = rel.LastIndexOf('\\');
            if (i < 0) return false;
            var parent = rel[..i];
            if (dirExcluded.TryGetValue(parent, out var ex)) return ex;
            ex = AncestorExcluded(parent) || filter.ExcludeDir(parent, Path.GetFileName(parent));
            dirExcluded[parent] = ex;
            return ex;
        }
        int n = 0;
        foreach (var item in list)
        {
            ct.ThrowIfCancellationRequested();
            var rel = item["Path"].GetValue<string>().Replace('/', '\\');
            var name = item["Name"].GetValue<string>();
            bool isDir = item["IsDir"]?.GetValue<bool>() == true;
            if (AncestorExcluded(rel)) continue;
            long mtime = DateTimeOffset.TryParse(item["ModTime"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto) ? dto.UtcTicks : 0;
            if (isDir)
            {
                if (filter.ExcludeDir(rel, name)) { dirExcluded[rel] = true; continue; }
                res.Entries[rel] = new FileEntry { Rel = rel, IsDir = true, Mtime = mtime };
            }
            else
            {
                long size = item["Size"]?.GetValue<long>() ?? 0;
                if (size < 0) size = 0; // Google Docs etc. report unknown size
                if (!filter.IncludeFile(rel, name, size, new DateTime(mtime, DateTimeKind.Utc))) continue;
                res.Entries[rel] = new FileEntry { Rel = rel, Size = size, Mtime = mtime };
            }
            if (++n % 500 == 0) progress?.Invoke(n);
        }
        progress?.Invoke(n);
        return res;
    }

    public bool FileExists(string rel)
    {
        var r = Rclone.Call("operations/stat", new { fs = Root, remote = R(rel) });
        return r["item"] is JsonObject o && o["IsDir"]?.GetValue<bool>() != true;
    }

    public void DeleteFile(string rel)
    {
        try { Rclone.Call("operations/deletefile", new { fs = Root, remote = R(rel) }); }
        catch (IOException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)) { }
    }

    public void MoveFile(string fromRel, string toRel) =>
        Rclone.Call("operations/movefile", new { srcFs = Root, srcRemote = R(fromRel), dstFs = Root, dstRemote = R(toRel) });

    public void MakeDir(string rel) => Rclone.Call("operations/mkdir", new { fs = Root, remote = R(rel) });

    public void RemoveEmptyDir(string rel)
    {
        try { Rclone.Call("operations/rmdir", new { fs = Root, remote = R(rel) }); }
        catch (IOException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)) { }
        catch (IOException ex) when (ex.Message.Contains("not empty", StringComparison.OrdinalIgnoreCase)) { throw new IOException("Folder is not empty (it has new or filtered files); left in place"); }
    }

    public void ArchiveFile(string rel, string session)
    {
        var dest = $"{HistoryRoot}/{session}/{R(rel)}";
        for (int n = 2; FileExists(dest); n++)
        {
            var dir = Path.GetDirectoryName(R(rel))?.Replace('\\', '/');
            var name = $"{Path.GetFileNameWithoutExtension(rel)} ({n}){Path.GetExtension(rel)}";
            dest = $"{HistoryRoot}/{session}/" + (string.IsNullOrEmpty(dir) ? name : dir + "/" + name);
        }
        MoveFile(rel, dest);
    }

    public List<HistoryItem> ListHistory(string side)
    {
        var items = new List<HistoryItem>();
        JsonArray list;
        try { list = Rclone.Call("operations/list", new { fs = Root, remote = HistoryRoot, opt = new { recurse = true, filesOnly = true, noMimeType = true } })["list"]?.AsArray(); }
        catch (IOException) { return items; }
        if (list == null) return items;
        foreach (var it in list)
        {
            var p = it["Path"].GetValue<string>(); // .synqra/history/<session>/<rel>
            var rest = p.StartsWith(HistoryRoot + "/") ? p[(HistoryRoot.Length + 1)..] : p;
            int slash = rest.IndexOf('/');
            if (slash < 0) continue;
            var session = rest[..slash];
            if (!DateTime.TryParseExact(session, HistoryStore.SessionFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;
            items.Add(new HistoryItem(side, Root, session, when, rest[(slash + 1)..].Replace('/', '\\'), p, it["Size"]?.GetValue<long>() ?? 0));
        }
        return items.OrderByDescending(i => i.Saved).ThenBy(i => i.Rel).ToList();
    }

    public void RestoreHistory(HistoryItem item)
    {
        if (FileExists(item.Rel)) ArchiveFile(item.Rel, DateTime.Now.ToString(HistoryStore.SessionFormat));
        Rclone.Call("operations/copyfile", new { srcFs = Root, srcRemote = item.FullPath, dstFs = Root, dstRemote = R(item.Rel) });
    }

    public void CopyHistoryTo(HistoryItem item, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        if (File.Exists(target)) File.Delete(target);
        Rclone.Call("operations/copyfile", new { srcFs = Root, srcRemote = item.FullPath, dstFs = Path.GetDirectoryName(target), dstRemote = Path.GetFileName(target) });
    }

    public int PurgeHistory(int keepDays)
    {
        if (keepDays <= 0) return 0;
        int removed = 0;
        List<string> sessions;
        try { sessions = Rclone.ListFolders(Root, HistoryRoot); } catch { return 0; }
        var cutoff = DateTime.Now.AddDays(-keepDays);
        foreach (var s in sessions)
        {
            if (DateTime.TryParseExact(s, HistoryStore.SessionFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) && when < cutoff)
            {
                try { Rclone.Call("operations/purge", new { fs = Root, remote = $"{HistoryRoot}/{s}" }); removed++; } catch { }
            }
        }
        return removed;
    }
}
