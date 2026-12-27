using System.Globalization;

namespace Synqra.Core;

public record HistoryItem(string Side, string Root, string Session, DateTime Saved, string Rel, string FullPath, long Size);

/// <summary>
/// Old and deleted file versions are kept at &lt;folder&gt;\.synqra\history\&lt;yyyy-MM-dd_HHmmss&gt;\&lt;original path&gt;.
/// They are plain files: you can also browse and copy them by hand in Explorer.
/// </summary>
public static class HistoryStore
{
    public const string SessionFormat = "yyyy-MM-dd_HHmmss";

    public static string HistoryDir(string root) => Path.Combine(root, FileFilter.MetaFolder, "history");

    public static void Archive(string root, string rel, string session)
    {
        var meta = Path.Combine(root, FileFilter.MetaFolder);
        if (!Directory.Exists(meta))
        {
            var di = Directory.CreateDirectory(meta);
            di.Attributes |= FileAttributes.Hidden;
        }
        var dest = Path.Combine(HistoryDir(root), session, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        // Never overwrite a saved version: add " (2)", " (3)"… if this path was already archived in this session.
        for (int n = 2; File.Exists(dest); n++)
            dest = Path.Combine(Path.GetDirectoryName(dest), $"{Path.GetFileNameWithoutExtension(rel)} ({n}){Path.GetExtension(rel)}");
        File.Move(Path.Combine(root, rel), dest);
    }

    public static List<HistoryItem> List(string side, string root)
    {
        var list = new List<HistoryItem>();
        var h = HistoryDir(root);
        if (!Directory.Exists(h)) return list;
        foreach (var sdir in Directory.GetDirectories(h))
        {
            var session = Path.GetFileName(sdir);
            if (!DateTime.TryParseExact(session, SessionFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;
            foreach (var f in Directory.EnumerateFiles(sdir, "*", SearchOption.AllDirectories))
            {
                try { list.Add(new HistoryItem(side, root, session, when, Path.GetRelativePath(sdir, f), f, new FileInfo(f).Length)); }
                catch { }
            }
        }
        return list.OrderByDescending(i => i.Saved).ThenBy(i => i.Rel).ToList();
    }

    /// <summary>Put a saved version back. Whatever is currently at the target goes into history first, so restoring is never destructive.</summary>
    public static string Restore(HistoryItem item, string targetPath = null)
    {
        var target = targetPath ?? Path.Combine(item.Root, item.Rel);
        if (File.Exists(target))
        {
            if (targetPath == null) Archive(item.Root, item.Rel, DateTime.Now.ToString(SessionFormat));
            else File.Delete(target);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.Copy(item.FullPath, target);
        return target;
    }

    public static int Purge(string root, int keepDays)
    {
        int removed = 0;
        var h = HistoryDir(root);
        if (!Directory.Exists(h) || keepDays <= 0) return 0;
        var cutoff = DateTime.Now.AddDays(-keepDays);
        foreach (var sdir in Directory.GetDirectories(h))
        {
            if (DateTime.TryParseExact(Path.GetFileName(sdir), SessionFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) && when < cutoff)
            {
                try { Directory.Delete(sdir, true); removed++; } catch { }
            }
        }
        return removed;
    }
}
