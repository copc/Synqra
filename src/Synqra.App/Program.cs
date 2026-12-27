using System.Runtime.InteropServices;
using Synqra.Core;

namespace Synqra.App;

static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        // Portable mode: put an empty file named "portable" next to Synqra.exe and all data stays in a "data" folder beside it.
        var exeDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(exeDir, "portable")) || File.Exists(Path.Combine(exeDir, "portable.txt")))
            Storage.DataDir = Path.Combine(exeDir, "data");

        int runIdx = Array.FindIndex(args, a => a.Equals("--run", StringComparison.OrdinalIgnoreCase));
        if (runIdx >= 0 || args.Any(a => a.Equals("--run-all", StringComparison.OrdinalIgnoreCase)))
            return RunHeadless(runIdx >= 0 && runIdx + 1 < args.Length ? args[runIdx + 1] : null, args.Any(a => a.Equals("--force", StringComparison.OrdinalIgnoreCase)));

        using var mutex = new Mutex(true, "Synqra_SingleInstance_" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Storage.DataDir.ToLowerInvariant()))), out bool first);
        if (!first)
        {
            MessageBox.Show("Synqra is already running. Look for its icon in the system tray (near the clock).", "Synqra", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Theme.Init(Storage.LoadSettings().Theme);
        Application.Run(new MainForm(startHidden: args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase))));
        return 0;
    }

    /// <summary>Command-line mode for Windows Task Scheduler or scripts. Exit codes: 0 ok, 1 errors, 2 safety stop, 3 job not found.</summary>
    static int RunHeadless(string jobName, bool force)
    {
        AttachConsole(-1);
        var jobs = Storage.LoadJobs();
        var selected = jobName == null ? jobs : jobs.Where(j => j.Name.Equals(jobName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (selected.Count == 0)
        {
            Console.WriteLine($"\nNo job named '{jobName}'. Jobs: {string.Join(", ", jobs.Select(j => j.Name))}");
            return 3;
        }
        int code = 0;
        foreach (var job in selected)
        {
            var eng = new SyncEngine();
            eng.Log += m => Console.WriteLine(m);
            try
            {
                var a = eng.Analyze(job, CancellationToken.None);
                if (a.SafetyTripped && !force)
                {
                    Console.WriteLine("SAFETY STOP: " + a.SafetyMessage + "\nRun with --force to proceed anyway.");
                    job.LastResult = "Safety stop";
                    code = Math.Max(code, 2);
                    continue;
                }
                var r = eng.Execute(job, a, CancellationToken.None);
                job.LastResult = (r.Failed > 0 ? "Errors: " : "OK: ") + r;
                if (r.Failed > 0) code = Math.Max(code, 1);
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                job.LastResult = "Error: " + ex.Message;
                code = Math.Max(code, 1);
            }
            job.LastRun = DateTime.Now;
        }
        // Re-read and merge so we don't clobber edits made in the GUI meanwhile.
        var fresh = Storage.LoadJobs();
        foreach (var j in selected)
        {
            var f = fresh.FirstOrDefault(x => x.Id == j.Id);
            if (f != null) { f.LastRun = j.LastRun; f.LastResult = j.LastResult; }
        }
        Storage.SaveJobs(fresh);
        return code;
    }
}
