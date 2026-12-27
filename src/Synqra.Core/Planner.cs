namespace Synqra.Core;

public static class Compare
{
    static readonly long Tolerance = TimeSpan.FromSeconds(2).Ticks; // FAT/exFAT store times in 2-second steps

    public static bool TimeSame(long t1, long t2, SyncJob job)
    {
        long d = Math.Abs(t1 - t2);
        if (d <= Tolerance) return true;
        if (job.TimeShiftTolerance)
        {
            // Daylight-saving / time-zone shifts move every timestamp by a whole number of hours.
            double hours = TimeSpan.FromTicks(d).TotalHours;
            double r = Math.Round(hours);
            if (r >= 1 && r <= 24 && Math.Abs(hours - r) * 3600 <= 2) return true;
        }
        return false;
    }

    public static bool Same(FileEntry a, FileEntry b, SyncJob job)
    {
        if (a.IsDir || b.IsDir) return a.IsDir == b.IsDir;
        return a.Size == b.Size && TimeSame(a.Mtime, b.Mtime, job);
    }

    public static bool SameAsState(FileEntry e, StateEntry s, bool left, SyncJob job)
    {
        if (e.IsDir || s.IsDir) return e.IsDir == s.IsDir;
        return e.Size == s.Size && TimeSame(e.Mtime, left ? s.LMtime : s.RMtime, job);
    }
}

public static class Planner
{
    public static List<SyncAction> Plan(SyncJob job, ScanResult L, ScanResult R, JobState state)
    {
        var acts = new List<SyncAction>();
        if (job.Mode == SyncMode.TwoWay) PlanTwoWay(job, L, R, state, acts);
        else PlanOneWay(job, L, R, job.Mode == SyncMode.Mirror, acts);

        if (job.DetectMoves)
        {
            PairMoves(acts, ActionKind.CopyRtoL, ActionKind.DeleteL, R, L, ActionKind.MoveL);
            PairMoves(acts, ActionKind.CopyLtoR, ActionKind.DeleteR, L, R, ActionKind.MoveR);
        }

        // Stable, readable order: folders first, then by path.
        return acts.OrderBy(a => a.Kind is ActionKind.MkdirL or ActionKind.MkdirR ? 0 : a.Kind is ActionKind.RmdirL or ActionKind.RmdirR ? 2 : 1)
                   .ThenBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static bool Failed(string rel, ScanResult L, ScanResult R) => L.IsUnderFailed(rel) || R.IsUnderFailed(rel);

    static SyncAction A(ActionKind k, string rel, long size, string reason) => new() { Kind = k, Path = rel, Size = size, Reason = reason };

    static void PlanOneWay(SyncJob job, ScanResult L, ScanResult R, bool mirror, List<SyncAction> acts)
    {
        foreach (var (rel, l) in L.Entries)
        {
            if (Failed(rel, L, R)) continue;
            R.Entries.TryGetValue(rel, out var r);
            if (l.IsDir)
            {
                if (r == null) acts.Add(A(ActionKind.MkdirR, rel, 0, "New folder"));
                else if (!r.IsDir) acts.Add(Mismatch(rel));
                continue;
            }
            if (r == null) acts.Add(A(ActionKind.CopyLtoR, rel, l.Size, "New file"));
            else if (r.IsDir) acts.Add(Mismatch(rel));
            else if (!Compare.Same(l, r, job))
                acts.Add(A(ActionKind.CopyLtoR, rel, l.Size, l.Mtime >= r.Mtime ? "Newer on left" : "Differs (left is the source)"));
        }
        if (!mirror) return;
        foreach (var (rel, r) in R.Entries)
        {
            if (L.Entries.ContainsKey(rel) || Failed(rel, L, R)) continue;
            acts.Add(r.IsDir ? A(ActionKind.RmdirR, rel, 0, "Not in source") : A(ActionKind.DeleteR, rel, r.Size, "Not in source"));
        }
    }

    static SyncAction Mismatch(string rel) => new() { Kind = ActionKind.Conflict, Path = rel, Reason = "A file on one side and a folder on the other", Enabled = false };

    static void PlanTwoWay(SyncJob job, ScanResult L, ScanResult R, JobState state, List<SyncAction> acts)
    {
        var keys = new HashSet<string>(L.Entries.Keys, StringComparer.OrdinalIgnoreCase);
        keys.UnionWith(R.Entries.Keys);
        keys.UnionWith(state.Entries.Keys);

        foreach (var rel in keys)
        {
            if (Failed(rel, L, R)) continue;
            L.Entries.TryGetValue(rel, out var l);
            R.Entries.TryGetValue(rel, out var r);
            state.Entries.TryGetValue(rel, out var s);
            if (l == null && r == null) continue;
            if (l != null && r != null && l.IsDir != r.IsDir) { acts.Add(Mismatch(rel)); continue; }

            if ((l ?? r).IsDir)
            {
                bool wasSynced = s != null && s.IsDir;
                if (l != null && r == null)
                    acts.Add(wasSynced && job.PropagateDeletes ? A(ActionKind.RmdirL, rel, 0, "Folder deleted on right") : A(ActionKind.MkdirR, rel, 0, "New folder on left"));
                else if (r != null && l == null)
                    acts.Add(wasSynced && job.PropagateDeletes ? A(ActionKind.RmdirR, rel, 0, "Folder deleted on left") : A(ActionKind.MkdirL, rel, 0, "New folder on right"));
                continue;
            }

            if (s != null && s.IsDir) s = null; // was a folder, now a file: treat as new
            bool lChanged = l != null && (s == null || !Compare.SameAsState(l, s, true, job));
            bool rChanged = r != null && (s == null || !Compare.SameAsState(r, s, false, job));

            if (l != null && r != null)
            {
                if (Compare.Same(l, r, job)) continue;
                if (s != null && !lChanged && !rChanged) continue; // in sync last time and untouched since (cloud may store times differently)
                if (s != null && lChanged && !rChanged) acts.Add(A(ActionKind.CopyLtoR, rel, l.Size, "Changed on left"));
                else if (s != null && rChanged && !lChanged) acts.Add(A(ActionKind.CopyRtoL, rel, r.Size, "Changed on right"));
                else acts.Add(Resolve(job, rel, l, r, s == null ? "Different on both sides (never synced)" : "Changed on both sides"));
            }
            else if (l != null)
            {
                if (s != null)
                {
                    if (lChanged) acts.Add(A(ActionKind.CopyLtoR, rel, l.Size, "Deleted on right but changed on left; keeping it"));
                    else if (job.PropagateDeletes) acts.Add(A(ActionKind.DeleteL, rel, l.Size, "Deleted on right"));
                    else acts.Add(A(ActionKind.CopyLtoR, rel, l.Size, "Deleted on right (deletions not synced)"));
                }
                else acts.Add(A(ActionKind.CopyLtoR, rel, l.Size, "New on left"));
            }
            else
            {
                if (s != null)
                {
                    if (rChanged) acts.Add(A(ActionKind.CopyRtoL, rel, r.Size, "Deleted on left but changed on right; keeping it"));
                    else if (job.PropagateDeletes) acts.Add(A(ActionKind.DeleteR, rel, r.Size, "Deleted on left"));
                    else acts.Add(A(ActionKind.CopyRtoL, rel, r.Size, "Deleted on left (deletions not synced)"));
                }
                else acts.Add(A(ActionKind.CopyRtoL, rel, r.Size, "New on right"));
            }
        }
    }

    static SyncAction Resolve(SyncJob job, string rel, FileEntry l, FileEntry r, string why)
    {
        switch (job.Conflict)
        {
            case ConflictPolicy.LeftWins: return A(ActionKind.CopyLtoR, rel, l.Size, why + ": left wins");
            case ConflictPolicy.RightWins: return A(ActionKind.CopyRtoL, rel, r.Size, why + ": right wins");
            case ConflictPolicy.KeepBoth:
                return new SyncAction { Kind = ActionKind.KeepBoth, Path = rel, NewPath = ConflictName(rel), Size = l.Size + r.Size, Reason = why + ": keeping both copies" };
            case ConflictPolicy.Skip:
                return new SyncAction { Kind = ActionKind.Conflict, Path = rel, Size = Math.Max(l.Size, r.Size), Reason = why + ": choose a side (right-click)", Enabled = false };
            default:
                return l.Mtime >= r.Mtime
                    ? A(ActionKind.CopyLtoR, rel, l.Size, why + ": newer on left wins")
                    : A(ActionKind.CopyRtoL, rel, r.Size, why + ": newer on right wins");
        }
    }

    public static string ConflictName(string rel)
    {
        var dir = Path.GetDirectoryName(rel);
        var name = Path.GetFileNameWithoutExtension(rel);
        var ext = Path.GetExtension(rel);
        var n = $"{name} (conflict from right {DateTime.Now:yyyy-MM-dd HHmm}){ext}";
        return string.IsNullOrEmpty(dir) ? n : Path.Combine(dir, n);
    }

    /// <summary>
    /// A rename shows up as "new file at B" + "deleted at A". When the deleted file and the new file
    /// have the same size and timestamp, do a quick move instead of copying the data again.
    /// </summary>
    static void PairMoves(List<SyncAction> acts, ActionKind copyKind, ActionKind delKind, ScanResult src, ScanResult dst, ActionKind moveKind)
    {
        static (long, long) Key(FileEntry e) => (e.Size, e.Mtime / TimeSpan.TicksPerSecond);

        var dels = acts.Where(a => a.Kind == delKind && a.Enabled && dst.Entries.TryGetValue(a.Path, out var e) && !e.IsDir && e.Size > 0)
                       .GroupBy(a => Key(dst.Entries[a.Path])).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
        if (dels.Count == 0) return;
        var copies = acts.Where(a => a.Kind == copyKind && a.Enabled && !dst.Entries.ContainsKey(a.Path) && src.Entries.ContainsKey(a.Path))
                         .GroupBy(a => Key(src.Entries[a.Path])).Where(g => g.Count() == 1);
        foreach (var g in copies)
        {
            if (!dels.TryGetValue(g.Key, out var del)) continue;
            var copy = g.First();
            acts.Remove(copy);
            acts.Remove(del);
            acts.Add(new SyncAction { Kind = moveKind, Path = del.Path, NewPath = copy.Path, Size = copy.Size, Reason = "Renamed or moved" });
        }
    }

    public static bool CheckSafety(SyncJob job, AnalysisResult a)
    {
        if (job.SafetyDeletePercent <= 0) return false;
        string msg = null;
        void Check(ActionKind k, ScanResult side, string name)
        {
            int del = a.Actions.Count(x => x.Kind == k && x.Enabled);
            int total = Math.Max(1, side.FileCount);
            double pct = del * 100.0 / total;
            if (del >= 10 && pct > job.SafetyDeletePercent)
                msg = (msg == null ? "" : msg + "\n") + $"This sync would delete {del:N0} of {total:N0} files on the {name} side ({pct:0}%).";
        }
        Check(ActionKind.DeleteL, a.Left, "left");
        Check(ActionKind.DeleteR, a.Right, "right");
        if (msg == null) return false;
        a.SafetyTripped = true;
        a.SafetyMessage = msg + "\nIf a drive was disconnected or a folder was emptied by mistake, this would spread the damage. (Deleted files would still be kept in history.)";
        return true;
    }
}
