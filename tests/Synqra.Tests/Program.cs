using Synqra.Core;

// Scenario tests for the sync engine. Each runs in fresh temp folders.
var tmpRoot = Path.Combine(Path.GetTempPath(), "SynqraTests_" + Guid.NewGuid().ToString("N")[..8]);
Storage.DataDir = Path.Combine(tmpRoot, "_data");
int pass = 0, fail = 0;
bool cloudMode = false;
Directory.CreateDirectory(tmpRoot);
var rcConf = Path.Combine(tmpRoot, "rclone.conf");
File.WriteAllText(rcConf, $"[sftest]\ntype = alias\nremote = {tmpRoot}\n");
Environment.SetEnvironmentVariable("RCLONE_CONFIG", rcConf);

void Test(string name, Action<string, string, SyncJob> body, SyncMode mode = SyncMode.TwoWay)
{
    name = (cloudMode ? "[cloud] " : "") + name;
    var dir = Path.Combine(tmpRoot, new string(name.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()));
    var L = Path.Combine(dir, "L"); var R = Path.Combine(dir, "R");
    Directory.CreateDirectory(L); Directory.CreateDirectory(R);
    var job = new SyncJob { Name = name, LeftPath = L, RightPath = cloudMode ? "sftest:" + Path.GetRelativePath(tmpRoot, R).Replace('\\', '/') : R, Mode = mode };
    try { body(L, R, job); pass++; Console.WriteLine($"PASS  {name}"); }
    catch (Exception ex) { fail++; Console.WriteLine($"FAIL  {name}: {ex.Message}"); }
}

static void W(string root, string rel, string text, DateTime? t = null)
{
    var p = Path.Combine(root, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(p));
    File.WriteAllText(p, text);
    if (t.HasValue) File.SetLastWriteTimeUtc(p, t.Value);
}
static string Rd(string root, string rel) => File.ReadAllText(Path.Combine(root, rel));
static bool Ex(string root, string rel) => File.Exists(Path.Combine(root, rel));
static void Assert(bool c, string msg) { if (!c) throw new Exception(msg); }

(AnalysisResult a, SyncResult r) Sync(SyncJob job)
{
    var eng = new SyncEngine();
    var a = eng.Analyze(job, CancellationToken.None);
    var r = eng.Execute(job, a, CancellationToken.None);
    Assert(r.Failed == 0, "errors: " + string.Join("; ", r.Errors));
    return (a, r);
}
int Count(AnalysisResult a, ActionKind k) => a.Actions.Count(x => x.Kind == k);
var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

void Suite() {
Test("backup copies new and changed, never deletes", (L, R, job) =>
{
    W(L, "a.txt", "A"); W(L, @"sub\b.txt", "B"); W(R, "extra.txt", "X");
    Sync(job);
    Assert(Rd(R, "a.txt") == "A" && Rd(R, @"sub\b.txt") == "B", "files not copied");
    Assert(Ex(R, "extra.txt"), "backup deleted an extra file");
    W(L, "a.txt", "A2", DateTime.UtcNow.AddMinutes(1));
    var (a, _) = Sync(job);
    Assert(Count(a, ActionKind.CopyLtoR) == 1, "expected 1 copy");
    Assert(Rd(R, "a.txt") == "A2", "change not copied");
    Assert(HistoryStore.List("R", R).Any(h => h.Rel == "a.txt"), "old version not kept in history");
    var (a3, _) = Sync(job);
    Assert(a3.Actions.Count == 0, "third run should be a no-op");
}, SyncMode.Backup);

Test("mirror removes extras to history", (L, R, job) =>
{
    W(L, "a.txt", "A"); W(R, "extra.txt", "X"); W(R, @"old\x.txt", "X");
    Sync(job);
    Assert(!Ex(R, "extra.txt") && !Directory.Exists(Path.Combine(R, "old")), "extras not removed");
    Assert(HistoryStore.List("R", R).Count == 2, "extras not in history");
}, SyncMode.Mirror);

Test("two-way first sync merges both sides", (L, R, job) =>
{
    W(L, "l.txt", "L"); W(R, "r.txt", "R"); W(R, @"deep\er\r2.txt", "R2");
    Sync(job);
    Assert(Ex(R, "l.txt") && Ex(L, "r.txt") && Ex(L, @"deep\er\r2.txt"), "not merged");
});

Test("two-way propagates edits and deletes both ways", (L, R, job) =>
{
    W(L, "a.txt", "A", t0); W(L, "b.txt", "B", t0); W(L, @"dir\c.txt", "C", t0);
    Sync(job);
    W(R, "a.txt", "A-edited-on-right", t0.AddHours(3).AddMinutes(7));
    File.Delete(Path.Combine(L, "b.txt"));
    Directory.Delete(Path.Combine(R, "dir"), true);
    var (a, _) = Sync(job);
    Assert(Rd(L, "a.txt") == "A-edited-on-right", "right edit not pulled");
    Assert(!Ex(R, "b.txt"), "left delete not propagated");
    Assert(!Directory.Exists(Path.Combine(L, "dir")), "right folder delete not propagated");
    Assert(HistoryStore.List("R", R).Any(h => h.Rel == "b.txt"), "deleted file not in history");
    Assert(Sync(job).a.Actions.Count == 0, "should be in sync now");
});

Test("conflict: newer wins and loser kept", (L, R, job) =>
{
    W(L, "doc.txt", "base", t0);
    Sync(job);
    W(L, "doc.txt", "left edit", t0.AddMinutes(10));
    W(R, "doc.txt", "right edit (newer)", t0.AddMinutes(20));
    var (a, _) = Sync(job);
    Assert(a.Actions.Single().Reason.Contains("both"), "not detected as conflict");
    Assert(Rd(L, "doc.txt") == "right edit (newer)", "newer did not win");
    Assert(HistoryStore.List("L", L).Any(h => h.Rel == "doc.txt"), "loser not in history");
});

Test("conflict: keep both", (L, R, job) =>
{
    job.Conflict = ConflictPolicy.KeepBoth;
    W(L, "doc.txt", "base", t0);
    Sync(job);
    W(L, "doc.txt", "LEFT", t0.AddMinutes(10));
    W(R, "doc.txt", "RIGHT!", t0.AddMinutes(20));
    Sync(job);
    var lc = Directory.GetFiles(L, "doc (conflict*").Single();
    var rc = Directory.GetFiles(R, "doc (conflict*").Single();
    Assert(Rd(L, "doc.txt") == "LEFT" && Rd(R, "doc.txt") == "LEFT", "original name should hold left version");
    Assert(File.ReadAllText(lc) == "RIGHT!" && File.ReadAllText(rc) == "RIGHT!", "conflict copy wrong");
    Assert(Sync(job).a.Actions.Count == 0, "should be in sync now");
});

Test("rename detected as move", (L, R, job) =>
{
    W(L, @"photos\big.jpg", new string('x', 50000), t0);
    Sync(job);
    Directory.CreateDirectory(Path.Combine(L, "archive"));
    File.Move(Path.Combine(L, @"photos\big.jpg"), Path.Combine(L, @"archive\big-renamed.jpg"));
    var (a, _) = Sync(job);
    Assert(Count(a, ActionKind.MoveR) == 1 && Count(a, ActionKind.CopyLtoR) == 0, "rename not detected: " + a.Summary());
    Assert(Ex(R, @"archive\big-renamed.jpg") && !Ex(R, @"photos\big.jpg"), "move not applied");
});

Test("safety stop when most files would be deleted", (L, R, job) =>
{
    for (int i = 0; i < 20; i++) W(L, $"f{i}.txt", "x");
    Sync(job);
    foreach (var f in Directory.GetFiles(L)) File.Delete(f);
    var a = new SyncEngine().Analyze(job, CancellationToken.None);
    Assert(a.SafetyTripped, "safety did not trip");
    Assert(a.Actions.Count(x => x.Kind == ActionKind.DeleteR) == 20, "expected 20 deletes planned");
});

Test("filters exclude files and folders", (L, R, job) =>
{
    job.Exclude = new() { "*.bak", "node_modules", "build/out/" };
    W(L, "keep.txt", "k"); W(L, "x.bak", "b"); W(L, @"node_modules\m.js", "m"); W(L, @"build\out\o.bin", "o"); W(L, @"build\keep.cfg", "c");
    Sync(job);
    Assert(Ex(R, "keep.txt") && Ex(R, @"build\keep.cfg"), "included files missing");
    Assert(!Ex(R, "x.bak") && !Directory.Exists(Path.Combine(R, "node_modules")) && !Directory.Exists(Path.Combine(R, @"build\out")), "excluded items copied");
}, SyncMode.Backup);

Test("include filter only syncs matches", (L, R, job) =>
{
    job.Include = new() { "*.docx", "*.xlsx" };
    W(L, "a.docx", "d"); W(L, "b.txt", "t"); W(L, @"s\c.xlsx", "x");
    Sync(job);
    Assert(Ex(R, "a.docx") && Ex(R, @"s\c.xlsx") && !Ex(R, "b.txt"), "include filter wrong");
}, SyncMode.Backup);

Test("missing two-way side refuses to run", (L, R, job) =>
{
    job.RightPath = Path.Combine(R, "..", "does-not-exist");
    try { new SyncEngine().Analyze(job, CancellationToken.None); throw new Exception("no error"); }
    catch (DirectoryNotFoundException) { }
});

Test("time-zone shift is not a change", (L, R, job) =>
{
    W(L, "a.txt", "same", t0); W(R, "a.txt", "same", t0.AddHours(1));
    var a = new SyncEngine().Analyze(job, CancellationToken.None);
    Assert(a.Actions.Count == 0, "1-hour shift treated as change");
});

Test("restore from history", (L, R, job) =>
{
    W(L, "a.txt", "v1", t0);
    Sync(job);
    W(L, "a.txt", "v2", t0.AddMinutes(5));
    Sync(job);
    var item = HistoryStore.List("R", R).Single(h => h.Rel == "a.txt");
    HistoryStore.Restore(item);
    Assert(Rd(R, "a.txt") == "v1", "not restored, got " + Rd(R, "a.txt") + " hist=" + string.Join(",", HistoryStore.List("R", R).Select(h => h.Session + ":" + h.Rel)));
    Assert(HistoryStore.List("R", R).Count == 2, "current version should be kept on restore");
}, SyncMode.Backup);

Test("history list and restore through backend", (L, R, job) =>
{
    W(L, @"d\a.txt", "v1", t0);
    Sync(job);
    W(L, @"d\a.txt", "v2", t0.AddMinutes(5));
    Sync(job);
    var fs = Backends.FromJobPath(job.RightPath);
    var item = fs.ListHistory("Right").Single();
    Assert(item.Rel == @"d\a.txt", "wrong history rel " + item.Rel);
    fs.RestoreHistory(item);
    Assert(Rd(R, @"d\a.txt") == "v1", "not restored");
    var outFile = Path.Combine(L, "..", "restored.txt");
    fs.CopyHistoryTo(item, outFile);
    Assert(File.ReadAllText(outFile) == "v1", "restore-to failed");
}, SyncMode.Backup);

Test("verify checksums and multithreaded copy", (L, R, job) =>
{
    job.VerifyHash = true; job.Threads = 8;
    var rnd = new Random(1);
    for (int i = 0; i < 60; i++) { var b = new byte[rnd.Next(0, 300_000)]; rnd.NextBytes(b); var p = Path.Combine(L, $"d{i % 5}", $"f{i}.bin"); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, b); }
    var (_, r) = Sync(job);
    Assert(r.Copied == 60, $"copied {r.Copied}");
    foreach (var f in Directory.GetFiles(L, "*", SearchOption.AllDirectories))
        Assert(File.ReadAllBytes(f).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(R, Path.GetRelativePath(L, f)))), "content mismatch");
}, SyncMode.Backup);

Test("deletion not propagated when option off", (L, R, job) =>
{
    job.PropagateDeletes = false;
    W(L, "a.txt", "A", t0);
    Sync(job);
    File.Delete(Path.Combine(R, "a.txt"));
    Sync(job);
    Assert(Ex(L, "a.txt") && Ex(R, "a.txt"), "file should be restored to right");
});

Test("move mode empties the left after copying", (L, R, job) =>
{
    job.MoveMode = true;
    W(L, "a.txt", "A"); W(L, @"sub\b.txt", "B");
    Sync(job);
    Assert(Rd(R, "a.txt") == "A" && Rd(R, @"sub\b.txt") == "B", "files not copied");
    Assert(!Ex(L, "a.txt") && !Ex(L, @"sub\b.txt"), "files still on the left");
    var (a2, _) = Sync(job);
    Assert(a2.Actions.Count(x => x.IsCopy || x.IsDelete) == 0, "second run should not touch the right");
    Assert(Ex(R, "a.txt"), "backup lost a moved file");
}, SyncMode.Backup);

Test("create missing folders when asked", (L, R, job) =>
{
    var missing = Path.Combine(Path.GetDirectoryName(L), "NewLeft");
    job.LeftPath = missing; job.CreateMissingFolders = true;
    Sync(job);
    Assert(Directory.Exists(missing), "left folder not created");
});

Test("copy option: skip creation time, safe copy off", (L, R, job) =>
{
    job.CopyCreationTime = false; job.SafeCopy = false;
    W(L, "a.txt", "A"); File.SetCreationTimeUtc(Path.Combine(L, "a.txt"), t0);
    W(R, "a.txt", "old", t0);
    Sync(job);
    Assert(Rd(R, "a.txt") == "A", "not copied");
    if (!cloudMode) Assert(File.GetCreationTimeUtc(Path.Combine(R, "a.txt")) != t0, "creation time was copied");
}, SyncMode.Backup);

Test("free-space check refuses an impossible copy", (L, R, job) =>
{
    if (cloudMode) return;
    W(L, "a.txt", "A");
    var eng = new SyncEngine();
    var a = eng.Analyze(job, CancellationToken.None);
    a.Actions.Single().Size = long.MaxValue / 4;
    try { eng.Execute(job, a, CancellationToken.None); throw new Exception("should have refused"); }
    catch (IOException ex) { Assert(ex.Message.StartsWith("Not enough space"), ex.Message); }
    Assert(!Ex(R, "a.txt"), "copied anyway");
}, SyncMode.Backup);

if (!cloudMode)
{
    Test("exclude hidden, system and empty folders", (L, R, job) =>
    {
        job.ExcludeHidden = true; job.ExcludeSystem = true; job.ExcludeEmptyFolders = true;
        W(L, "keep.txt", "K"); W(L, "hid.txt", "H"); W(L, "sys.txt", "S");
        File.SetAttributes(Path.Combine(L, "hid.txt"), FileAttributes.Hidden);
        File.SetAttributes(Path.Combine(L, "sys.txt"), FileAttributes.System);
        Directory.CreateDirectory(Path.Combine(L, @"empty\deeper"));
        W(L, @"full\f.txt", "F");
        Sync(job);
        Assert(Ex(R, "keep.txt") && Ex(R, @"full\f.txt"), "normal files missing");
        Assert(!Ex(R, "hid.txt") && !Ex(R, "sys.txt"), "hidden/system file copied");
        Assert(!Directory.Exists(Path.Combine(R, "empty")), "empty folder copied");
    }, SyncMode.Mirror);

    Test("links: skip vs follow a junction", (L, R, job) =>
    {
        var target = Path.Combine(Path.GetDirectoryName(L), "Target");
        W(target, "t.txt", "T");
        var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(L, "J")}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true });
        mk.WaitForExit();
        W(L, "a.txt", "A");
        job.Links = LinkMode.FilesOnly;
        Sync(job);
        Assert(!Ex(R, @"J\t.txt"), "junction followed by default");
        job.Links = LinkMode.Follow;
        Sync(job);
        Assert(Rd(R, @"J\t.txt") == "T", "junction not followed");
    }, SyncMode.Backup);
}

}
Suite();
if (Rclone.IsAvailable) { cloudMode = true; Suite(); Rclone.Shutdown(); } else Console.WriteLine("rclone not found: cloud tests skipped");
Console.WriteLine($"\n{pass} passed, {fail} failed");
try { Directory.Delete(tmpRoot, true); } catch { }
return fail == 0 ? 0 : 1;
