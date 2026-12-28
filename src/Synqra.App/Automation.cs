using System.Collections.Concurrent;
using Synqra.Core;

namespace Synqra.App;

/// <summary>One automatic run waiting to start.</summary>
sealed record AutoRequest(SyncJob Job, string Reason, AutoAction Action, int Attempt = 0)
{
    public DateTime NotBefore { get; init; } = DateTime.MinValue;
}

/// <summary>
/// Runs jobs without you. Triggers (file change, folders connect, Synqra start, timer, schedule, after another job)
/// put a job in a queue; queued jobs start one after another (or a few at a time) when their conditions allow:
/// AutoRun is on, the time window is open, the PC is on AC power if required, and the job isn't already running.
/// A trigger for a job that's already queued is ignored.
/// </summary>
sealed class AutomationService : IDisposable
{
    readonly Func<IReadOnlyList<SyncJob>> _jobs;
    readonly Func<string, bool> _isRunning;
    readonly Func<int> _runningCount;
    readonly Func<int> _maxParallel;
    readonly Func<AutoRequest, Task<bool>> _run;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    readonly Dictionary<string, List<FileSystemWatcher>> _watchers = new();
    readonly ConcurrentDictionary<string, DateTime> _lastEvent = new(), _firstEvent = new();
    readonly Dictionary<string, DateTime> _lastPeriodic = new(), _lastSchedCheck = new(), _startDue = new();
    readonly Dictionary<string, bool> _available = new();
    readonly List<AutoRequest> _queue = new();
    readonly DateTime _started = DateTime.Now;
    DateTime _lastTick = DateTime.Now;
    bool _paused;

    /// <summary>Raised when the queue changes, so the window can show "Waiting…" states.</summary>
    public event Action Changed;

    public AutomationService(Func<IReadOnlyList<SyncJob>> jobs, Func<string, bool> isRunning, Func<int> runningCount, Func<int> maxParallel, Func<AutoRequest, Task<bool>> run, bool paused)
    {
        _jobs = jobs; _isRunning = isRunning; _runningCount = runningCount; _maxParallel = maxParallel; _run = run; _paused = paused;
        var now = DateTime.Now;
        foreach (var job in _jobs())
        {
            _lastSchedCheck[job.Id] = Minute(now);
            if (job.Auto.OnStart) _startDue[job.Id] = now.AddSeconds(Math.Max(0, job.Auto.StartDelaySec));
            // Catch up a scheduled run missed while the PC was off or Synqra was closed (only for jobs that have run before).
            if (job.Auto.OnSchedule && job.Auto.CatchUpMissed && job.LastRun is { } last)
            {
                var prev = job.Auto.Schedule.Previous(now, TimeSpan.FromDays(7));
                if (prev != null && last < prev) Enqueue(job, "missed scheduled run", job.Auto.ScheduleAction);
            }
        }
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Rebuild();
    }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; if (value) { lock (_queue) _queue.Clear(); _lastEvent.Clear(); _firstEvent.Clear(); } Changed?.Invoke(); }
    }

    public bool IsQueued(string jobId) { lock (_queue) return _queue.Any(q => q.Job.Id == jobId); }

    /// <summary>Why a queued job is waiting, or null.</summary>
    public string WaitReason(SyncJob job)
    {
        AutoRequest q;
        lock (_queue) q = _queue.FirstOrDefault(x => x.Job.Id == job.Id);
        if (q == null) return null;
        var now = DateTime.Now;
        if (q.NotBefore > now) return $"retry at {q.NotBefore:t}";
        if (!job.Auto.InWindow(now)) return $"waiting for {job.Auto.WindowStart}";
        if (job.Auto.OnlyOnAcPower && OnBattery) return "waiting for AC power";
        return "queued";
    }

    static bool OnBattery => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
    static DateTime Minute(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);

    public void Enqueue(SyncJob job, string reason, AutoAction action, int attempt = 0, DateTime? notBefore = null)
    {
        if (_paused) return;
        lock (_queue)
        {
            if (_queue.Any(q => q.Job.Id == job.Id)) return;
            _queue.Add(new AutoRequest(job, reason, action, attempt) { NotBefore = notBefore ?? DateTime.MinValue });
        }
        Changed?.Invoke();
    }

    /// <summary>Called after every run (manual or automatic) so the timer restarts and chained jobs start.</summary>
    public void JobFinished(SyncJob job, bool ok, bool synced)
    {
        _lastPeriodic[job.Id] = DateTime.Now;
        _lastEvent.TryRemove(job.Id, out _); _firstEvent.TryRemove(job.Id, out _);
        if (!synced) return;
        foreach (var next in _jobs())
            if (next.Id != job.Id && next.Auto.AfterJobId == job.Id && (ok || !next.Auto.AfterJobOnlyIfOk))
                Enqueue(next, "after " + job.Name, next.Auto.AfterJobAction);
    }

    /// <summary>Next time a timer or schedule trigger will fire, for display.</summary>
    public DateTime? NextRun(SyncJob job)
    {
        DateTime? best = null;
        var now = DateTime.Now;
        if (job.Auto.Periodic)
        {
            var last = _lastPeriodic.TryGetValue(job.Id, out var l) ? l : job.LastRun ?? _started;
            var t = last + job.Auto.Period;
            best = t < now ? now : t;
        }
        if (job.Auto.OnSchedule && job.Auto.Schedule.Next(now) is { } s && (best == null || s < best)) best = s;
        return best;
    }

    public void Rebuild()
    {
        foreach (var list in _watchers.Values) foreach (var w in list) w.Dispose();
        _watchers.Clear();
        var now = DateTime.Now;
        foreach (var job in _jobs())
        {
            if (!_lastSchedCheck.ContainsKey(job.Id)) _lastSchedCheck[job.Id] = Minute(now);
            if (!job.Auto.OnFileChange) continue;
            var list = new List<FileSystemWatcher>();
            var roots = new List<string> { PathResolver.Resolve(job.LeftPath) };
            if (job.Mode == SyncMode.TwoWay) roots.Add(PathResolver.Resolve(job.RightPath));
            foreach (var root in roots)
            {
                if (root == null || Backends.IsCloud(root) || !Directory.Exists(root)) continue;
                try
                {
                    var w = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        InternalBufferSize = 64 * 1024,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    var id = job.Id;
                    FileSystemEventHandler h = (_, e) => OnChange(id, e.FullPath);
                    w.Created += h; w.Changed += h; w.Deleted += h;
                    w.Renamed += (_, e) => OnChange(id, e.FullPath);
                    w.Error += (_, _) => Touch(id); // buffer overflow: just resync
                    w.EnableRaisingEvents = true;
                    list.Add(w);
                }
                catch { }
            }
            _watchers[job.Id] = list;
        }
    }

    void OnChange(string jobId, string path)
    {
        if (_isRunning(jobId)) return; // our own writes
        if (path.Contains("\\" + FileFilter.MetaFolder, StringComparison.OrdinalIgnoreCase) ||
            path.Contains("\\" + FileFilter.LegacyMetaFolder, StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(FileFilter.TempSuffix, StringComparison.OrdinalIgnoreCase)) return;
        Touch(jobId);
    }

    void Touch(string jobId)
    {
        var now = DateTime.Now;
        _lastEvent[jobId] = now;
        _firstEvent.TryAdd(jobId, now);
    }

    void Tick()
    {
        var now = DateTime.Now;
        bool woke = (now - _lastTick).TotalMinutes > 2; // PC was asleep, or the clock jumped
        _lastTick = now;
        bool rebuild = false;
        foreach (var job in _jobs())
        {
            var a = job.Auto;

            // Folders connect
            if (a.OnFolderConnect || a.OnFileChange)
            {
                bool avail = PathResolver.IsAvailable(job.LeftPath) && PathResolver.IsAvailable(job.RightPath);
                bool had = _available.TryGetValue(job.Id, out var prev);
                _available[job.Id] = avail;
                if (had && !prev && avail)
                {
                    if (a.OnFileChange) rebuild = true;
                    if (a.OnFolderConnect) Enqueue(job, "folders connected", a.FolderConnectAction);
                }
            }

            // Synqra start (+ delay)
            if (_startDue.TryGetValue(job.Id, out var due) && now >= due)
            {
                _startDue.Remove(job.Id);
                if (a.OnStart) Enqueue(job, "Synqra started", a.StartAction);
            }

            // File change: quiet for Delay seconds, or changes kept coming for 5 minutes
            if (a.OnFileChange && _lastEvent.TryGetValue(job.Id, out var last))
            {
                var first = _firstEvent.TryGetValue(job.Id, out var f) ? f : last;
                if ((now - last).TotalSeconds >= Math.Max(1, a.FileChangeDelaySec) || (now - first).TotalMinutes >= 5)
                {
                    _lastEvent.TryRemove(job.Id, out _); _firstEvent.TryRemove(job.Id, out _);
                    Enqueue(job, "files changed", a.FileChangeAction);
                }
            }

            // Periodically (the timer counts from the last run, so it survives restarts)
            if (a.Periodic)
            {
                if (!_lastPeriodic.TryGetValue(job.Id, out var lp)) lp = _lastPeriodic[job.Id] = job.LastRun ?? _started;
                if (now - lp >= a.Period)
                {
                    _lastPeriodic[job.Id] = now;
                    Enqueue(job, "timer", a.PeriodicAction);
                }
            }

            // On schedule: check every minute that passed since the last tick
            var m = Minute(now);
            if (!_lastSchedCheck.TryGetValue(job.Id, out var checkedTo)) checkedTo = m;
            if (m > checkedTo)
            {
                if (a.OnSchedule && (!woke || a.CatchUpMissed))
                {
                    var from = checkedTo.AddMinutes(1);
                    if (m - from > TimeSpan.FromDays(2)) from = m - TimeSpan.FromDays(2);
                    for (var t = from; t <= m; t = t.AddMinutes(1))
                        if (a.Schedule.Matches(t)) { Enqueue(job, t == m ? "schedule" : "missed scheduled run", a.ScheduleAction); break; }
                }
                _lastSchedCheck[job.Id] = m;
            }
        }
        if (rebuild) Rebuild();
        Dispatch(now);
    }

    void Dispatch(DateTime now)
    {
        if (_paused) return;
        while (_runningCount() < Math.Max(1, _maxParallel()))
        {
            AutoRequest next;
            lock (_queue)
            {
                next = _queue.FirstOrDefault(q => q.NotBefore <= now && !_isRunning(q.Job.Id) && q.Job.Auto.InWindow(now) && !(q.Job.Auto.OnlyOnAcPower && OnBattery));
                if (next == null) return;
                _queue.Remove(next);
            }
            Changed?.Invoke();
            Start(next);
        }
    }

    async void Start(AutoRequest req)
    {
        bool ok;
        try { ok = await _run(req); } catch { ok = false; }
        var a = req.Job.Auto;
        if (!ok && req.Attempt < a.RetryCount && !_paused)
            Enqueue(req.Job, "retry", req.Action, req.Attempt + 1, DateTime.Now.AddMinutes(Math.Max(1, a.RetryMinutes)));
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (var list in _watchers.Values) foreach (var w in list) w.Dispose();
    }
}
