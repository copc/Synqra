using System.Text.Json.Serialization;

namespace Synqra.Core;

/// <summary>What an automatic trigger does: a full sync, or just an analyze (preview) with a notification.</summary>
public enum AutoAction { Sync, Analyze }

/// <summary>What to do with the PC after a job finishes.</summary>
public enum PowerAction { Nothing, Sleep, Hibernate, ShutDown }

/// <summary>When to show a tray notification for automatic runs.</summary>
public enum NotifyMode { Default, Never, ErrorsOnly, ChangesAndErrors, Always }

/// <summary>Everything that makes a job run by itself, and what happens around each run.</summary>
public class AutoOptions
{
    // ── Triggers ──
    public bool OnFileChange { get; set; }
    /// <summary>Seconds to wait after the last change before syncing (changes that never stop still sync after 5 minutes).</summary>
    public int FileChangeDelaySec { get; set; } = 20;
    public AutoAction FileChangeAction { get; set; }

    public bool OnFolderConnect { get; set; }
    public AutoAction FolderConnectAction { get; set; }

    public bool OnStart { get; set; }
    public int StartDelaySec { get; set; }
    public AutoAction StartAction { get; set; }

    public bool Periodic { get; set; }
    public int PeriodHours { get; set; } = 2;
    public int PeriodMinutes { get; set; }
    public AutoAction PeriodicAction { get; set; }

    public bool OnLogoff { get; set; }

    public bool OnSchedule { get; set; }
    public CronSchedule Schedule { get; set; } = new();
    public AutoAction ScheduleAction { get; set; }
    /// <summary>If the PC was off or asleep at a scheduled time, run once as soon as possible.</summary>
    public bool CatchUpMissed { get; set; } = true;

    /// <summary>Run this job after another job finishes (job Id), e.g. back up to USB after syncing to the NAS.</summary>
    public string AfterJobId { get; set; }
    public bool AfterJobOnlyIfOk { get; set; } = true;
    public AutoAction AfterJobAction { get; set; }

    // ── Conditions ──
    /// <summary>Automatic syncs stop for review when more than this share of files would change. 0 = no limit.</summary>
    public int MaxChangedPercent { get; set; }
    public bool OnlyOnAcPower { get; set; }
    public bool UseTimeWindow { get; set; }
    public string WindowStart { get; set; } = "22:00";
    public string WindowEnd { get; set; } = "06:00";
    /// <summary>Retry a failed automatic run this many times.</summary>
    public int RetryCount { get; set; }
    public int RetryMinutes { get; set; } = 5;
    /// <summary>Stop a run that takes longer than this. 0 = no limit.</summary>
    public int MaxRunMinutes { get; set; }

    // ── Before / after ──
    /// <summary>Program to run before analyzing. A non-zero exit code stops the job.</summary>
    public string PreCommand { get; set; } = "";
    /// <summary>Program to run after the job. %JOBNAME% %RESULT% %LOGPATH% %CHANGED% %ERRORS% are replaced.</summary>
    public string PostCommand { get; set; } = "";
    public bool PostOnlyOnErrors { get; set; }
    /// <summary>Program to run after an Analyze that is not followed by a Sync (Analyze-only runs).</summary>
    public string AnalyzeCommand { get; set; } = "";
    /// <summary>Clear the list of changes after an automatic run finishes.</summary>
    public bool ClearListAfterRun { get; set; }
    public NotifyMode Notify { get; set; } = NotifyMode.Default;
    public PowerAction AfterRun { get; set; }
    public bool AfterRunOnlyIfOk { get; set; } = true;
    public bool AfterRunAutoOnly { get; set; } = true;

    [JsonIgnore] public bool AnyTrigger => OnFileChange || OnFolderConnect || OnStart || Periodic || OnLogoff || OnSchedule || !string.IsNullOrEmpty(AfterJobId);
    [JsonIgnore] public TimeSpan Period => TimeSpan.FromMinutes(Math.Max(1, PeriodHours * 60 + PeriodMinutes));

    /// <summary>True when the time-of-day window (if any) allows a run now. Windows may wrap midnight (22:00–06:00).</summary>
    public bool InWindow(DateTime now)
    {
        if (!UseTimeWindow) return true;
        if (!TimeSpan.TryParse(WindowStart, out var s) || !TimeSpan.TryParse(WindowEnd, out var e) || s == e) return true;
        var t = now.TimeOfDay;
        return s < e ? t >= s && t < e : t >= s || t < e;
    }

    /// <summary>Short text for the job list, e.g. "real-time · every 2 h · 03:30 daily".</summary>
    public string Describe(Func<string, string> jobName = null)
    {
        var p = new List<string>();
        if (OnFileChange) p.Add("real-time");
        if (Periodic) p.Add("every " + FormatPeriod(PeriodHours, PeriodMinutes));
        if (OnSchedule) p.Add(Schedule.Describe());
        if (OnFolderConnect) p.Add("on connect");
        if (OnStart) p.Add("at start");
        if (OnLogoff) p.Add("at sign-out");
        if (!string.IsNullOrEmpty(AfterJobId)) p.Add("after " + (jobName?.Invoke(AfterJobId) ?? "another job"));
        return string.Join(" · ", p);
    }

    public static string FormatPeriod(int h, int m) =>
        h > 0 && m > 0 ? $"{h} h {m} min" : h > 0 ? $"{h} h" : $"{Math.Max(1, m)} min";
}

/// <summary>
/// A cron-style schedule: Minute, Hour, Day of week, Day of month, Month.
/// Each field: empty = any; "5" one value; "1,3,5" a list; "9-17" a range; "0-23/2" a range with a step; "*/15" every 15.
/// </summary>
public class CronSchedule
{
    public string Minute { get; set; } = "0";
    public string Hour { get; set; } = "3";
    /// <summary>0 = Sunday … 6 = Saturday.</summary>
    public string DayOfWeek { get; set; } = "";
    public string DayOfMonth { get; set; } = "";
    public string Month { get; set; } = "";

    public bool Matches(DateTime t) =>
        Field(Minute, 0, 59, t.Minute) && Field(Hour, 0, 23, t.Hour) && Field(DayOfWeek, 0, 6, (int)t.DayOfWeek) &&
        Field(DayOfMonth, 1, 31, t.Day) && Field(Month, 1, 12, t.Month);

    /// <summary>The first matching minute after <paramref name="from"/>, searching up to ~2 years ahead.</summary>
    public DateTime? Next(DateTime from)
    {
        var t = new DateTime(from.Year, from.Month, from.Day, from.Hour, from.Minute, 0).AddMinutes(1);
        var end = t.AddDays(800);
        while (t < end)
        {
            if (!Field(Month, 1, 12, t.Month)) { t = new DateTime(t.Year, t.Month, 1).AddMonths(1); continue; }
            if (!Field(DayOfMonth, 1, 31, t.Day) || !Field(DayOfWeek, 0, 6, (int)t.DayOfWeek)) { t = t.Date.AddDays(1); continue; }
            if (!Field(Hour, 0, 23, t.Hour)) { t = t.Date.AddHours(t.Hour + 1); continue; }
            if (Field(Minute, 0, 59, t.Minute)) return t;
            t = t.AddMinutes(1);
        }
        return null;
    }

    /// <summary>The most recent matching minute at or before <paramref name="now"/>, looking back at most <paramref name="maxBack"/>.</summary>
    public DateTime? Previous(DateTime now, TimeSpan maxBack)
    {
        var t = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        var stop = t - maxBack;
        while (t >= stop)
        {
            if (Matches(t)) return t;
            t = t.AddMinutes(-1);
        }
        return null;
    }

    /// <summary>Returns an error message for the first invalid field, or null.</summary>
    public string Validate()
    {
        foreach (var (name, v, lo, hi) in new[] { ("Minute", Minute, 0, 59), ("Hour", Hour, 0, 23), ("Day of week", DayOfWeek, 0, 6), ("Day of month", DayOfMonth, 1, 31), ("Month", Month, 1, 12) })
            if (!TryParse(v, lo, hi, out _)) return $"{name}: \"{v}\" isn't valid. Use a number from {lo} to {hi}, a list (1,3,5), a range (1-5) or a step (*/15).";
        if (Next(DateTime.Now) == null) return "This schedule never matches a real date.";
        return null;
    }

    public string Describe()
    {
        static bool Any(string s) => string.IsNullOrWhiteSpace(s) || s.Trim() == "*";
        string time;
        if (int.TryParse(Hour, out var h) && int.TryParse(Minute, out var m)) time = $"{h:00}:{m:00}";
        else if (Any(Hour) && int.TryParse(Minute, out m)) time = $"hourly at :{m:00}";
        else time = $"min {Show(Minute)} hr {Show(Hour)}";
        string days = Any(DayOfWeek) ? "" : " " + DaysText(DayOfWeek);
        string dom = Any(DayOfMonth) ? "" : $" on day {DayOfMonth}";
        string mon = Any(Month) ? "" : $" in month {Month}";
        if (days == "" && dom == "" && mon == "" && !time.StartsWith("hourly") && !time.StartsWith("min")) return time + " daily";
        return (time + days + dom + mon).Trim();
    }

    static string Show(string s) => string.IsNullOrWhiteSpace(s) ? "*" : s;

    static readonly string[] DayNames = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
    static string DaysText(string spec)
    {
        if (!TryParse(spec, 0, 6, out var set) || set == null) return spec;
        var d = set.OrderBy(x => x).ToList();
        if (d.SequenceEqual(new[] { 1, 2, 3, 4, 5 })) return "weekdays";
        if (d.SequenceEqual(new[] { 0, 6 })) return "weekends";
        return string.Join(",", d.Select(x => DayNames[x]));
    }

    static bool Field(string spec, int lo, int hi, int value) =>
        TryParse(spec, lo, hi, out var set) && (set == null || set.Contains(value));

    /// <summary>Parses a field into a set of allowed values (null = any).</summary>
    public static bool TryParse(string spec, int lo, int hi, out HashSet<int> set)
    {
        set = null;
        if (string.IsNullOrWhiteSpace(spec) || spec.Trim() == "*") return true;
        var result = new HashSet<int>();
        foreach (var raw in spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw; int step = 1;
            var slash = part.IndexOf('/');
            if (slash >= 0)
            {
                if (!int.TryParse(part[(slash + 1)..], out step) || step < 1) return false;
                part = part[..slash];
            }
            int a, b;
            if (part == "*" || part == "") { a = lo; b = hi; }
            else if (part.Contains('-'))
            {
                var ab = part.Split('-');
                if (ab.Length != 2 || !int.TryParse(ab[0], out a) || !int.TryParse(ab[1], out b)) return false;
            }
            else
            {
                if (!int.TryParse(part, out a)) return false;
                b = slash >= 0 ? hi : a;
            }
            if (a < lo || b > hi || a > b) return false;
            for (int v = a; v <= b; v += step) result.Add(v);
        }
        if (result.Count == 0) return false;
        set = result;
        return true;
    }
}
