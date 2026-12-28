using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Synqra.Core;

public class SyncEngine
{
    public event Action<string> Log;
    public event Action<SyncProgress> Progress;

    static readonly object FileLogLock = new();
    string _logFile;

    void Write(string msg)
    {
        Log?.Invoke(msg);
        if (_logFile == null) return;
        try
        {
            lock (FileLogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logFile));
                File.AppendAllText(_logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }

    // ───────────────────────────── Analyze ─────────────────────────────

    public AnalysisResult Analyze(SyncJob job, CancellationToken ct)
    {
        _logFile = Storage.LogFileFor(job);
        var left = Backends.FromJobPath(job.LeftPath) ?? throw new InvalidOperationException($"Left folder is not available: {job.LeftPath}");
        var right = Backends.FromJobPath(job.RightPath) ?? throw new InvalidOperationException($"Right folder is not available: {job.RightPath}");

        Write($"── Analyze '{job.Name}' ({job.ModeDescription}): {left.Root}  ⇄  {right.Root}");
        if (!left.Exists())
        {
            if (job.CreateMissingFolders && (!left.IsLocal || Directory.Exists(Path.GetPathRoot(left.Root))))
            {
                left.CreateRoot();
                Write($"  Created left folder {left.Root}");
            }
            else throw new DirectoryNotFoundException($"Left folder not found: {left.Root}");
        }
        if (!right.Exists())
        {
            // A backup target that doesn't exist yet is fine; a missing two-way side is not (it may be an unplugged drive).
            bool parentOk = !right.IsLocal || Directory.Exists(Path.GetPathRoot(right.Root));
            if ((job.Mode != SyncMode.TwoWay || job.CreateMissingFolders) && parentOk)
            {
                right.CreateRoot();
                Write($"  Created destination folder {right.Root}");
            }
            else throw new DirectoryNotFoundException($"Right folder not found: {right.Root}");
        }
        if (left.IsLocal && right.IsLocal && IsNested(left.Root, right.Root))
            throw new InvalidOperationException("The left and right folders overlap (one is inside the other). Pick separate folders.");

        var filter = new FileFilter(job);
        var sw = Stopwatch.StartNew();
        Report("Scanning left", 0, 0, 0, 0, left.Root);
        var L = left.Scan(filter, ct, n => Report("Scanning left", 0, 0, n, 0, left.Root));
        Report("Scanning right", 0, 0, 0, 0, right.Root);
        var R = right.Scan(filter, ct, n => Report("Scanning right", 0, 0, n, 0, right.Root));
        foreach (var e in L.Errors.Concat(R.Errors)) Write("  ! " + e);
        if (job.ExcludeEmptyFolders) Scanner.PruneEmptyFolders(L, R);

        var state = Storage.LoadState(job.Id);
        if (state == null || !SamePath(state.LeftRoot, left.Root) || !SamePath(state.RightRoot, right.Root))
        {
            if (state != null) Write("  Folders changed since the last sync: treating this as a first sync (nothing will be deleted).");
            state = new JobState();
        }

        var res = new AnalysisResult { LeftRoot = left.Root, RightRoot = right.Root, LeftFs = left, RightFs = right, Left = L, Right = R };
        res.Actions = Planner.Plan(job, L, R, state);
        Planner.CheckSafety(job, res);
        Write($"  Scanned {L.FileCount:N0} files left, {R.FileCount:N0} files right in {Util.FormatDuration(sw.Elapsed)}. {res.Summary()}");
        if (res.SafetyTripped) Write("  ⚠ SAFETY: " + res.SafetyMessage.Split('\n')[0]);
        Report("Analyzed", 0, 0, 0, 0, null);
        return res;
    }

    static bool SamePath(string a, string b) =>
        string.Equals((a ?? "").TrimEnd('\\', '/'), (b ?? "").TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    static bool IsNested(string a, string b)
    {
        a = Path.TrimEndingDirectorySeparator(a) + "\\";
        b = Path.TrimEndingDirectorySeparator(b) + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    // ───────────────────────────── Execute ─────────────────────────────

    SyncJob _job;
    string _session;
    long _bytesDone, _bytesTotal;
    int _itemsDone, _itemsTotal;
    Stopwatch _clock;
    long _lastReportTicks;

    public SyncResult Execute(SyncJob job, AnalysisResult a, CancellationToken ct)
    {
        _logFile = Storage.LogFileFor(job);
        _job = job;
        _session = DateTime.Now.ToString(HistoryStore.SessionFormat);
        _clock = Stopwatch.StartNew();
        var result = new SyncResult();
        var todo = a.Actions.Where(x => x.Enabled && !x.Done && x.Kind != ActionKind.Conflict).ToList();
        _bytesTotal = todo.Where(x => x.IsCopy || x.Kind == ActionKind.KeepBoth).Sum(x => x.Size);
        _bytesDone = 0; _itemsDone = 0; _itemsTotal = todo.Count;
        var LF = a.LeftFs; var RF = a.RightFs;
        bool cloud = !LF.IsLocal || !RF.IsLocal;
        if (cloud) Rclone.SetBandwidth(job.BandwidthKBps);
        Write($"── Sync '{job.Name}': {todo.Count:N0} operations, {Util.FormatBytes(_bytesTotal)} to transfer");

        if (job.CheckFreeSpace)
        {
            void Room(IBackend fs, ActionKind kind, string side)
            {
                if (!fs.IsLocal) return;
                long need = todo.Where(x => x.Kind == kind || x.Kind == ActionKind.KeepBoth).Sum(x => x.Size);
                if (need <= 0) return;
                try
                {
                    var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(fs.Root)));
                    if (drive.IsReady && drive.AvailableFreeSpace < need + (8L << 20))
                        throw new IOException($"Not enough space on the {side} drive: {Util.FormatBytes(need)} to copy, {Util.FormatBytes(drive.AvailableFreeSpace)} free. Nothing was copied.");
                }
                catch (ArgumentException) { } // network paths: let the copy find out
            }
            Room(RF, ActionKind.CopyLtoR, "right");
            Room(LF, ActionKind.CopyRtoL, "left");
        }

        void Run(SyncAction act, Action op, bool retry = false)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                if (retry) WithRetry(op, ct); else op();
                act.Done = true;
                lock (result)
                {
                    switch (act.Kind)
                    {
                        case ActionKind.CopyLtoR: case ActionKind.CopyRtoL: result.Copied++; result.Bytes += act.Size; break;
                        case ActionKind.KeepBoth: result.Copied += 2; result.Bytes += act.Size; break;
                        case ActionKind.DeleteL: case ActionKind.DeleteR: result.Deleted++; break;
                        case ActionKind.MoveL: case ActionKind.MoveR: result.Moved++; break;
                        default: result.Folders++; break;
                    }
                }
                Write($"  {act.KindLabel.Substring(3)}: {act.DisplayPath}");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                act.Error = ex.Message;
                lock (result) { result.Failed++; result.Errors.Add($"{act.DisplayPath}: {ex.Message}"); }
                Write($"  ! FAILED {act.KindLabel.Substring(3)}: {act.DisplayPath}: {ex.Message}");
            }
            finally
            {
                Interlocked.Increment(ref _itemsDone);
                MaybeReport(act.Path);
            }
        }

        // 1. Folders to create
        foreach (var act in todo.Where(x => x.Kind is ActionKind.MkdirL or ActionKind.MkdirR))
            Run(act, () => (act.Kind == ActionKind.MkdirL ? LF : RF).MakeDir(act.Path));

        // 2. Moves / renames (fast, no data copied)
        foreach (var act in todo.Where(x => x.Kind is ActionKind.MoveL or ActionKind.MoveR))
        {
            var fs = act.Kind == ActionKind.MoveL ? LF : RF;
            Run(act, () => MoveWithin(fs, act.Path, act.NewPath));
        }

        // 3. Conflicts resolved as "keep both"
        foreach (var act in todo.Where(x => x.Kind == ActionKind.KeepBoth))
            Run(act, () =>
            {
                MoveWithin(RF, act.Path, act.NewPath);                // right's version → conflict name
                Transfer(RF, LF, act.NewPath, false, ct);              // share it with the left
                Transfer(LF, RF, act.Path, false, ct);                 // left's version takes the original name
            });

        // 4. Copies, in parallel
        var copies = todo.Where(x => x.IsCopy).OrderBy(x => x.Size).ToList();
        int threads = Math.Clamp(job.Threads, 1, 32);
        try
        {
            Parallel.ForEach(copies, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct }, act =>
            {
                bool ltr = act.Kind == ActionKind.CopyLtoR;
                var (src, dst) = ltr ? (LF, RF) : (RF, LF);
                var scanned = (ltr ? a.Left : a.Right).Entries.GetValueOrDefault(act.Path);
                Run(act, () =>
                {
                    if (job.SkipChangedSinceAnalyze && src.IsLocal && scanned != null)
                    {
                        var fi = new FileInfo(Path.Combine(src.Root, act.Path));
                        if (!fi.Exists || fi.LastWriteTimeUtc.Ticks != scanned.Mtime || (fi.Length != scanned.Size && !fi.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                            throw new IOException("Skipped: the file changed again after Analyze. It will sync next time.");
                    }
                    Transfer(src, dst, act.Path, (ltr ? a.Right : a.Left).Entries.ContainsKey(act.Path), ct);
                    // Move mode (backup only): the copy is safe on the right, so take it off the left.
                    if (ltr && job.MoveMode && job.Mode == SyncMode.Backup) Remove(LF, act.Path);
                }, retry: true);
            });
        }
        catch (OperationCanceledException) { }

        // 5. Deletes (into history when versioning is on)
        foreach (var act in todo.Where(x => x.IsDelete))
        {
            var fs = act.Kind == ActionKind.DeleteL ? LF : RF;
            Run(act, () => Remove(fs, act.Path));
        }

        // 6. Empty folders to remove, deepest first
        foreach (var act in todo.Where(x => x.Kind is ActionKind.RmdirL or ActionKind.RmdirR).OrderByDescending(x => x.Path.Count(c => c == '\\')))
            Run(act, () => (act.Kind == ActionKind.RmdirL ? LF : RF).RemoveEmptyDir(act.Path));

        result.Cancelled = ct.IsCancellationRequested;
        if (cloud) Rclone.SetBandwidth(0);

        // Snapshot the result so the next two-way run can tell deletions from additions.
        try
        {
            var copied = new HashSet<string>(todo.Where(x => x.Done && (x.IsCopy || x.Kind == ActionKind.KeepBoth)).SelectMany(x => new[] { x.Path, x.NewPath }).Where(p => p != null), StringComparer.OrdinalIgnoreCase);
            SaveState(job, a, copied);
        }
        catch (Exception ex) { Write("  ! Could not save sync state: " + ex.Message); }

        if (job.Versioning && job.KeepVersionsDays > 0)
        {
            try { LF.PurgeHistory(job.KeepVersionsDays); RF.PurgeHistory(job.KeepVersionsDays); } catch { }
        }

        result.Elapsed = _clock.Elapsed;
        Write($"── Done: {result}");
        Report("Done", _bytesDone, _bytesTotal, _itemsDone, _itemsTotal, null);
        return result;
    }

    void SaveState(SyncJob job, AnalysisResult a, HashSet<string> copiedThisRun)
    {
        var filter = new FileFilter(job);
        var L = a.LeftFs.Scan(filter, CancellationToken.None, null);
        var R = a.RightFs.Scan(filter, CancellationToken.None, null);
        if (job.ExcludeEmptyFolders) Scanner.PruneEmptyFolders(L, R);
        var old = Storage.LoadState(job.Id);
        var st = new JobState { LeftRoot = a.LeftRoot, RightRoot = a.RightRoot, Saved = DateTime.Now };
        foreach (var (rel, l) in L.Entries)
        {
            if (!R.Entries.TryGetValue(rel, out var r) || l.IsDir != r.IsDir) continue;
            // Some cloud services can't store a file's original time; a file we just copied counts as in sync if the size matches.
            if (!l.IsDir && !Compare.Same(l, r, job) && !(copiedThisRun.Contains(rel) && l.Size == r.Size)) continue;
            st.Entries[rel] = new StateEntry { IsDir = l.IsDir, Size = l.Size, LMtime = l.Mtime, RMtime = r.Mtime };
        }
        // Keep what we knew about folders that could not be read this time.
        if (old != null && SamePath(old.LeftRoot, a.LeftRoot) && SamePath(old.RightRoot, a.RightRoot))
            foreach (var (rel, e) in old.Entries)
                if ((L.IsUnderFailed(rel) || R.IsUnderFailed(rel)) && !st.Entries.ContainsKey(rel)) st.Entries[rel] = e;
        Storage.SaveState(job.Id, st);
    }

    // ───────────────────────────── File operations ─────────────────────────────

    /// <summary>Copy one file between any two sides (local ⇄ local, local ⇄ cloud, cloud ⇄ cloud).</summary>
    void Transfer(IBackend src, IBackend dst, string rel, bool dstExists, CancellationToken ct)
    {
        if (src.IsLocal && dst.IsLocal)
        {
            LocalCopy(Path.Combine(src.Root, rel), Path.Combine(dst.Root, rel), dst, rel, ct);
            return;
        }
        var srcSpec = new { fs = src.Root, remote = rel.Replace('\\', '/') };
        var target = dstExists ? rel + FileFilter.TempSuffix : rel; // upload beside the old file first, so a failed upload loses nothing
        Rclone.RunJob("operations/copyfile", new Dictionary<string, object>
        {
            ["srcFs"] = srcSpec.fs, ["srcRemote"] = srcSpec.remote,
            ["dstFs"] = dst.Root, ["dstRemote"] = target.Replace('\\', '/'),
        }, ct, d => { Interlocked.Add(ref _bytesDone, d); MaybeReport(rel); });
        if (dstExists)
        {
            Remove(dst, rel);
            dst.MoveFile(target, rel);
        }
    }

    void LocalCopy(string src, string dst, IBackend dstFs, string dstRel, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        // Safe copy writes beside the old file and swaps it in at the end. Without it, the old file is moved away first and the copy is written in place.
        bool safe = _job.SafeCopy;
        if (!safe && File.Exists(dst)) Remove(dstFs, dstRel);
        var tmp = safe ? dst + FileFilter.TempSuffix : dst;
        var info = new FileInfo(src);
        var buf = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            // FileShare.ReadWrite lets us copy files that another program has open (logs, apps that allow sharing).
            using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
            using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                output.SetLength(input.Length);
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    output.Write(buf, 0, n);
                    Interlocked.Add(ref _bytesDone, n);
                    Throttle();
                    MaybeReport(dstRel);
                }
                output.SetLength(output.Position);
            }
            File.SetLastWriteTimeUtc(tmp, info.LastWriteTimeUtc);
            if (_job.CopyCreationTime) File.SetCreationTimeUtc(tmp, info.CreationTimeUtc);

            if (_job.VerifyHash && !HashEqual(src, tmp))
                throw new IOException("Verification failed: the copy's checksum does not match the original");

            if (safe)
            {
                if (File.Exists(dst)) Remove(dstFs, dstRel);
                File.Move(tmp, dst, true);
            }
            if (_job.CopyAttributes)
            {
                var attrs = info.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive);
                if (attrs != 0) File.SetAttributes(dst, File.GetAttributes(dst) | attrs);
            }
        }
        catch
        {
            try { if (safe && File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    static bool HashEqual(string a, string b)
    {
        static byte[] H(string p)
        {
            using var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
            return SHA256.HashData(s);
        }
        return H(a).AsSpan().SequenceEqual(H(b));
    }

    /// <summary>Delete a file, or, with versioning on, move it into .synqra/history so it can be restored.</summary>
    void Remove(IBackend fs, string rel)
    {
        if (_job.UseRecycleBin && fs.IsLocal) RecycleBin.Send(Path.Combine(fs.Root, rel));
        else if (_job.Versioning) fs.ArchiveFile(rel, _session);
        else fs.DeleteFile(rel);
    }

    /// <summary>Runs a copy, retrying while the file is locked (up to WaitForLocksMinutes) or the connection drops (up to RetrySeconds).</summary>
    void WithRetry(Action op, CancellationToken ct)
    {
        var start = Stopwatch.StartNew();
        int wait = 2;
        while (true)
        {
            try { op(); return; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                bool locked = ex is IOException io && (io.HResult & 0xFFFF) is 32 or 33; // sharing / lock violation
                bool transient = !locked && IsTransient(ex);
                double budget = locked ? _job.WaitForLocksMinutes * 60.0 : transient ? _job.RetrySeconds : 0;
                if (start.Elapsed.TotalSeconds + wait > budget) throw;
                Write($"  … {(locked ? "file is in use" : "connection problem")}, retrying in {wait}s: {ex.Message}");
                if (ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(wait))) ct.ThrowIfCancellationRequested();
                wait = Math.Min(wait * 2, 30);
            }
        }
    }

    static bool IsTransient(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException => false,
        IOException io when io.Message.StartsWith("Verification") || io.Message.StartsWith("Skipped") || io.Message.StartsWith("Not enough") => false,
        IOException io when (io.HResult & 0xFFFF) is 112 or 39 => false, // disk full
        IOException or HttpRequestException or TimeoutException => true,
        _ => ex.InnerException != null && IsTransient(ex.InnerException),
    };

    void MoveWithin(IBackend fs, string fromRel, string toRel)
    {
        if (fs.IsLocal && File.Exists(Path.Combine(fs.Root, toRel))) Remove(fs, toRel);
        fs.MoveFile(fromRel, toRel);
    }

    void Throttle()
    {
        if (_job.BandwidthKBps <= 0) return;
        double expectedSec = Interlocked.Read(ref _bytesDone) / (_job.BandwidthKBps * 1024.0);
        double ahead = expectedSec - _clock.Elapsed.TotalSeconds;
        if (ahead > 0.01) Thread.Sleep(TimeSpan.FromSeconds(Math.Min(ahead, 2)));
    }

    void MaybeReport(string current)
    {
        long now = _clock.ElapsedTicks;
        long last = Interlocked.Read(ref _lastReportTicks);
        if (now - last < Stopwatch.Frequency / 8) return;
        if (Interlocked.CompareExchange(ref _lastReportTicks, now, last) != last) return;
        Report("Syncing", Interlocked.Read(ref _bytesDone), _bytesTotal, _itemsDone, _itemsTotal, current);
    }

    void Report(string phase, long bd, long bt, int id, int it, string cur)
    {
        var secs = _clock?.Elapsed.TotalSeconds ?? 0;
        Progress?.Invoke(new SyncProgress { Phase = phase, BytesDone = bd, BytesTotal = bt, ItemsDone = id, ItemsTotal = it, Current = cur, BytesPerSecond = secs > 0.5 ? bd / secs : 0 });
    }
}
