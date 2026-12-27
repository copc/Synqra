using System.Collections.Concurrent;
using Synqra.Core;

namespace Synqra.App;

/// <summary>
/// Runs jobs without you: on a timer, the moment files change (real-time), or when a USB/network drive shows up.
/// </summary>
sealed class AutomationService : IDisposable
{
    readonly Func<IReadOnlyList<SyncJob>> _jobs;
    readonly Func<string, bool> _isRunning;
    readonly Action<SyncJob, string> _trigger;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    readonly Dictionary<string, List<FileSystemWatcher>> _watchers = new();
    readonly ConcurrentDictionary<string, DateTime> _lastEvent = new();
    readonly Dictionary<string, DateTime> _lastScheduled = new();
    readonly Dictionary<string, bool> _available = new();
    readonly DateTime _started = DateTime.Now;
    public bool Paused { get; set; }

    public AutomationService(Func<IReadOnlyList<SyncJob>> jobs, Func<string, bool> isRunning, Action<SyncJob, string> trigger)
    {
        _jobs = jobs; _isRunning = isRunning; _trigger = trigger;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Rebuild();
    }

    public void Rebuild()
    {
        foreach (var list in _watchers.Values) foreach (var w in list) w.Dispose();
        _watchers.Clear();
        foreach (var job in _jobs())
        {
            if (!job.RealTime) continue;
            var list = new List<FileSystemWatcher>();
            var roots = new List<string> { PathResolver.Resolve(job.LeftPath) };
            if (job.Mode == SyncMode.TwoWay) roots.Add(PathResolver.Resolve(job.RightPath));
            foreach (var root in roots)
            {
                if (root == null || !Directory.Exists(root)) continue;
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
                    w.Error += (_, _) => _lastEvent[id] = DateTime.Now; // buffer overflow → just resync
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
            path.EndsWith(FileFilter.TempSuffix, StringComparison.OrdinalIgnoreCase)) return;
        _lastEvent[jobId] = DateTime.Now;
    }

    void Tick()
    {
        var now = DateTime.Now;
        bool rebuild = false;
        foreach (var job in _jobs())
        {
            // Drive arrival
            if (job.OnDriveConnect || job.RealTime)
            {
                bool avail = PathResolver.IsAvailable(job.LeftPath) && PathResolver.IsAvailable(job.RightPath);
                bool had = _available.TryGetValue(job.Id, out var prev);
                _available[job.Id] = avail;
                if (had && !prev && avail)
                {
                    if (job.RealTime) rebuild = true;
                    if (job.OnDriveConnect && !Paused && !_isRunning(job.Id)) { _trigger(job, "drive connected"); continue; }
                }
            }
            if (Paused || _isRunning(job.Id)) continue;

            // Real-time: wait for 3 quiet seconds after the last change so we don't sync half-written files.
            if (job.RealTime && _lastEvent.TryGetValue(job.Id, out var last) && (now - last).TotalSeconds >= 3)
            {
                _lastEvent.TryRemove(job.Id, out _);
                _trigger(job, "files changed");
                continue;
            }

            // Schedule (catches up a missed run at start-up)
            if (job.IntervalMinutes > 0)
            {
                if (!_lastScheduled.TryGetValue(job.Id, out var ls)) ls = _lastScheduled[job.Id] = job.LastRun ?? _started;
                if ((now - ls).TotalMinutes >= job.IntervalMinutes)
                {
                    _lastScheduled[job.Id] = now;
                    _trigger(job, "scheduled");
                }
            }
        }
        if (rebuild) Rebuild();
    }

    public void NoteRan(string jobId)
    {
        _lastScheduled[jobId] = DateTime.Now;
        _lastEvent.TryRemove(jobId, out _);
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (var list in _watchers.Values) foreach (var w in list) w.Dispose();
    }
}
