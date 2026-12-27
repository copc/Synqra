using System.Text.Json;

namespace Synqra.Core;

/// <summary>How files flow between the two folders.</summary>
public enum SyncMode
{
    /// <summary>Changes, additions and deletions flow in both directions.</summary>
    TwoWay,
    /// <summary>Left → Right. New and changed files are copied; nothing on the right is ever deleted.</summary>
    Backup,
    /// <summary>Left → Right. The right side is made an exact copy (extra files on the right are removed to history).</summary>
    Mirror
}

/// <summary>What to do when a file changed on both sides since the last sync.</summary>
public enum ConflictPolicy { NewerWins, KeepBoth, LeftWins, RightWins, Skip }

public class SyncJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Job";
    public string LeftPath { get; set; } = "";
    public string RightPath { get; set; } = "";
    public SyncMode Mode { get; set; } = SyncMode.TwoWay;
    public ConflictPolicy Conflict { get; set; } = ConflictPolicy.NewerWins;
    public bool PropagateDeletes { get; set; } = true;

    // Filters
    public List<string> Include { get; set; } = new();
    public List<string> Exclude { get; set; } = new() { "Thumbs.db", "desktop.ini", "~$*", "*.tmp", ".DS_Store", "$RECYCLE.BIN/", "System Volume Information/" };
    public long MinSizeKB { get; set; }
    public long MaxSizeKB { get; set; }
    public int SkipOlderThanDays { get; set; }

    // Versioning & safety
    public bool Versioning { get; set; } = true;
    public int KeepVersionsDays { get; set; } = 30;
    public int SafetyDeletePercent { get; set; } = 50;
    public bool VerifyHash { get; set; }

    // Smart compare / transfer
    public bool DetectMoves { get; set; } = true;
    public bool TimeShiftTolerance { get; set; } = true;
    public int Threads { get; set; } = 4;
    public int BandwidthKBps { get; set; }

    // Automation
    public int IntervalMinutes { get; set; }
    public bool RealTime { get; set; }
    public bool OnDriveConnect { get; set; }

    // Status
    public DateTime? LastRun { get; set; }
    public string LastResult { get; set; } = "";

    public SyncJob Clone() => JsonSerializer.Deserialize<SyncJob>(JsonSerializer.Serialize(this));

    public string ModeDescription => Mode switch
    {
        SyncMode.TwoWay => "Two-way sync",
        SyncMode.Backup => "Backup (Left → Right)",
        SyncMode.Mirror => "Mirror (Left → Right, exact copy)",
        _ => Mode.ToString()
    };
}

public class AppSettings
{
    public bool MinimizeToTray { get; set; } = true;
    public bool NotifyOnAutoSync { get; set; } = true;
    /// <summary>"System" (match Windows), "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";
}

public class FileEntry
{
    public string Rel { get; set; }
    public bool IsDir { get; set; }
    public long Size { get; set; }
    /// <summary>Last write time, UTC ticks.</summary>
    public long Mtime { get; set; }
}

public class StateEntry
{
    public bool IsDir { get; set; }
    public long Size { get; set; }
    public long LMtime { get; set; }
    public long RMtime { get; set; }
}

/// <summary>Snapshot of what both sides looked like after the last successful sync. Lets two-way mode tell a deletion from a new file.</summary>
public class JobState
{
    public string LeftRoot { get; set; } = "";
    public string RightRoot { get; set; } = "";
    public DateTime Saved { get; set; }
    public Dictionary<string, StateEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public enum ActionKind
{
    CopyLtoR, CopyRtoL,
    DeleteL, DeleteR,
    MoveL, MoveR,
    MkdirL, MkdirR,
    RmdirL, RmdirR,
    KeepBoth,
    Conflict
}

public class SyncAction
{
    public ActionKind Kind { get; set; }
    public string Path { get; set; }
    /// <summary>Move target, or the conflict copy name for KeepBoth.</summary>
    public string NewPath { get; set; }
    public long Size { get; set; }
    public string Reason { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool Done { get; set; }
    public string Error { get; set; }

    public bool IsDelete => Kind is ActionKind.DeleteL or ActionKind.DeleteR;
    public bool IsCopy => Kind is ActionKind.CopyLtoR or ActionKind.CopyRtoL;

    public string KindLabel => Kind switch
    {
        ActionKind.CopyLtoR => "→  Copy to Right",
        ActionKind.CopyRtoL => "←  Copy to Left",
        ActionKind.DeleteL => "✕  Delete on Left",
        ActionKind.DeleteR => "✕  Delete on Right",
        ActionKind.MoveL => "↷  Move on Left",
        ActionKind.MoveR => "↷  Move on Right",
        ActionKind.MkdirL => "+  New folder Left",
        ActionKind.MkdirR => "+  New folder Right",
        ActionKind.RmdirL => "−  Remove folder Left",
        ActionKind.RmdirR => "−  Remove folder Right",
        ActionKind.KeepBoth => "⇄  Keep both",
        ActionKind.Conflict => "⚠  Conflict",
        _ => Kind.ToString()
    };

    public string DisplayPath => NewPath != null && Kind is ActionKind.MoveL or ActionKind.MoveR ? $"{Path}  →  {NewPath}" : Path;
}

public class AnalysisResult
{
    public string LeftRoot { get; set; }
    public string RightRoot { get; set; }
    public IBackend LeftFs { get; set; }
    public IBackend RightFs { get; set; }
    public ScanResult Left { get; set; }
    public ScanResult Right { get; set; }
    public List<SyncAction> Actions { get; set; } = new();
    public bool SafetyTripped { get; set; }
    public string SafetyMessage { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;

    public string Summary()
    {
        var parts = new List<string>();
        void Add(int n, string what) { if (n > 0) parts.Add($"{n:N0} {what}"); }
        var en = Actions.Where(a => a.Enabled).ToList();
        long bytesR = en.Where(a => a.Kind == ActionKind.CopyLtoR).Sum(a => a.Size);
        long bytesL = en.Where(a => a.Kind == ActionKind.CopyRtoL).Sum(a => a.Size);
        int cR = en.Count(a => a.Kind == ActionKind.CopyLtoR), cL = en.Count(a => a.Kind == ActionKind.CopyRtoL);
        if (cR > 0) parts.Add($"{cR:N0} to copy right ({Util.FormatBytes(bytesR)})");
        if (cL > 0) parts.Add($"{cL:N0} to copy left ({Util.FormatBytes(bytesL)})");
        Add(en.Count(a => a.IsDelete), "to delete");
        Add(en.Count(a => a.Kind is ActionKind.MoveL or ActionKind.MoveR), "moved/renamed");
        Add(en.Count(a => a.Kind is ActionKind.MkdirL or ActionKind.MkdirR), "new folders");
        Add(en.Count(a => a.Kind is ActionKind.RmdirL or ActionKind.RmdirR), "folders to remove");
        Add(en.Count(a => a.Kind == ActionKind.KeepBoth), "conflicts (keep both)");
        Add(Actions.Count(a => a.Kind == ActionKind.Conflict && !a.Enabled), "unresolved conflicts");
        int skipped = Actions.Count(a => !a.Enabled && a.Kind != ActionKind.Conflict);
        Add(skipped, "unchecked");
        return parts.Count == 0 ? "Everything is in sync." : string.Join("  ·  ", parts);
    }
}

public class SyncResult
{
    public int Copied, Deleted, Moved, Folders, Failed;
    public long Bytes;
    public TimeSpan Elapsed;
    public List<string> Errors { get; } = new();
    public bool Cancelled;

    public override string ToString()
    {
        var s = $"{Copied:N0} copied ({Util.FormatBytes(Bytes)}), {Deleted:N0} deleted, {Moved:N0} moved, {Folders:N0} folder changes";
        if (Failed > 0) s += $", {Failed:N0} FAILED";
        if (Cancelled) s += " (stopped)";
        return s + $" in {Util.FormatDuration(Elapsed)}";
    }
}

public class SyncProgress
{
    public string Phase { get; set; }
    public long BytesDone { get; set; }
    public long BytesTotal { get; set; }
    public int ItemsDone { get; set; }
    public int ItemsTotal { get; set; }
    public string Current { get; set; }
    public double BytesPerSecond { get; set; }
}

public static class Util
{
    public static string FormatBytes(long b)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = b; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{b} B" : $"{v:0.#} {u[i]}";
    }

    public static string FormatDuration(TimeSpan t) =>
        t.TotalSeconds < 60 ? $"{t.TotalSeconds:0.0}s" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes}m {t.Seconds}s" : $"{(int)t.TotalHours}h {t.Minutes}m";
}
