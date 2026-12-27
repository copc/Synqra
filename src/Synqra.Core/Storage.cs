using System.Text.Json;
using System.Text.Json.Serialization;

namespace Synqra.Core;

/// <summary>Jobs, settings, sync state and logs. Lives in %APPDATA%\Synqra unless a portable data folder is set.</summary>
public static class Storage
{
    public static string DataDir { get; set; } =
        Environment.GetEnvironmentVariable("SYNQRA_DATA") ??
        Environment.GetEnvironmentVariable("SYNCFORGE_DATA") ??
        DefaultDataDir();

    /// <summary>%APPDATA%\Synqra. The first time, copies jobs and settings from the old %APPDATA%\SyncForge folder (the app's earlier name). The old folder is left in place.</summary>
    static string DefaultDataDir()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "Synqra");
        var old = Path.Combine(appData, "SyncForge");
        try
        {
            if (!Directory.Exists(dir) && Directory.Exists(old))
            {
                var tmp = dir + ".migrating";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                foreach (var src in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(tmp, Path.GetRelativePath(old, src));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(src, dest);
                }
                Directory.CreateDirectory(tmp);
                Directory.Move(tmp, dir);
            }
        }
        catch { /* fall back to starting fresh; the old folder is untouched */ }
        return dir;
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    static string JobsFile => Path.Combine(DataDir, "jobs.json");
    static string SettingsFile => Path.Combine(DataDir, "settings.json");
    static string StateDir => Path.Combine(DataDir, "state");
    public static string LogDir => Path.Combine(DataDir, "logs");

    public static List<SyncJob> LoadJobs() => Load<List<SyncJob>>(JobsFile) ?? new();
    public static void SaveJobs(IEnumerable<SyncJob> jobs) => Save(JobsFile, jobs.ToList());
    public static AppSettings LoadSettings() => Load<AppSettings>(SettingsFile) ?? new();
    public static void SaveSettings(AppSettings s) => Save(SettingsFile, s);

    public static JobState LoadState(string jobId)
    {
        var s = Load<JobState>(Path.Combine(StateDir, jobId + ".json"));
        if (s != null && s.Entries.Comparer != StringComparer.OrdinalIgnoreCase)
            s.Entries = new Dictionary<string, StateEntry>(s.Entries, StringComparer.OrdinalIgnoreCase);
        return s;
    }

    public static void SaveState(string jobId, JobState s) => Save(Path.Combine(StateDir, jobId + ".json"), s);

    public static void DeleteState(string jobId)
    {
        var f = Path.Combine(StateDir, jobId + ".json");
        if (File.Exists(f)) File.Delete(f);
    }

    public static string LogFileFor(SyncJob job)
    {
        var safe = string.Concat(job.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(LogDir, $"{safe}_{DateTime.Now:yyyy-MM}.log");
    }

    static T Load<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
        }
        catch { return null; }
    }

    static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, true);
    }
}

/// <summary>Resolves "[VolumeLabel]\folder" portable paths (find a USB drive by its name, whatever letter it gets) and %ENV% variables.</summary>
public static class PathResolver
{
    public static string Resolve(string p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        p = Environment.ExpandEnvironmentVariables(p.Trim());
        if (Backends.IsCloud(p)) return p;
        if (p.StartsWith("["))
        {
            int end = p.IndexOf(']');
            if (end < 0) return null;
            var label = p.Substring(1, end - 1);
            var rest = p.Substring(end + 1).TrimStart('\\', '/');
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.IsReady && string.Equals(d.VolumeLabel, label, StringComparison.OrdinalIgnoreCase))
                        return Path.Combine(d.RootDirectory.FullName, rest);
                }
                catch { }
            }
            return null;
        }
        return Path.GetFullPath(p);
    }

    public static bool IsAvailable(string p)
    {
        var r = Resolve(p);
        if (r != null && Backends.IsCloud(r)) return true; // assume online; a failed run reports the problem
        return r != null && Directory.Exists(r);
    }
}
