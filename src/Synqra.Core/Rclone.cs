using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Synqra.Core;

/// <summary>
/// Talks to rclone (https://rclone.org) for cloud storage: OneDrive, Google Drive, Dropbox, Nextcloud/WebDAV, Box, S3, SFTP and 70+ more.
/// One background "rclone rcd" process is started on first use and driven over a localhost HTTP API with a random password.
/// Accounts live in rclone's normal config file, so they're shared with the rclone command line.
/// </summary>
public static class Rclone
{
    static readonly object Gate = new();
    static Process _proc;
    static HttpClient _http;
    static IntPtr _jobHandle;

    /// <summary>Finds rclone.exe: beside Synqra, in an "rclone" subfolder, in third_party\rclone (dev), or on PATH.</summary>
    public static string ExePath
    {
        get
        {
            var baseDir = AppContext.BaseDirectory;
            var candidates = new List<string>
            {
                Path.Combine(baseDir, "rclone.exe"),
                Path.Combine(baseDir, "rclone", "rclone.exe"),
            };
            // Development layout: walk up to the repo's third_party folder.
            var d = new DirectoryInfo(baseDir);
            for (int i = 0; i < 7 && d != null; i++, d = d.Parent)
                candidates.Add(Path.Combine(d.FullName, "third_party", "rclone", "rclone.exe"));
            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                candidates.Add(Path.Combine(p.Trim(), "rclone.exe"));
            return candidates.FirstOrDefault(File.Exists);
        }
    }

    public static bool IsAvailable => ExePath != null;

    static HttpClient Client()
    {
        lock (Gate)
        {
            if (_http != null && _proc != null && !_proc.HasExited) return _http;
            var exe = ExePath ?? throw new InvalidOperationException("rclone.exe was not found. Put rclone.exe next to Synqra.exe to use cloud storage.");
            int port;
            using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
            var pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in new[] { "rcd", "--rc-addr", $"127.0.0.1:{port}", "--rc-user", "synqra", "--rc-pass", pass, "--log-level", "NOTICE" })
                psi.ArgumentList.Add(a);
            _proc = Process.Start(psi);
            _proc.OutputDataReceived += (_, _) => { };
            _proc.ErrorDataReceived += (_, _) => { };
            _proc.BeginOutputReadLine(); _proc.BeginErrorReadLine();
            TieToThisProcess(_proc);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();

            _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = Timeout.InfiniteTimeSpan };
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes("synqra:" + pass)));
            // Wait for it to come up.
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(15))
            {
                try
                {
                    var r = _http.PostAsync("rc/noop", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                    if (r.IsSuccessStatusCode) return _http;
                }
                catch { }
                if (_proc.HasExited) break;
                Thread.Sleep(100);
            }
            throw new InvalidOperationException("Could not start rclone.");
        }
    }

    public static JsonNode Call(string method, object args = null, CancellationToken ct = default)
    {
        var http = Client();
        var json = args == null ? "{}" : JsonSerializer.Serialize(args);
        using var resp = http.PostAsync(method, new StringContent(json, Encoding.UTF8, "application/json"), ct).GetAwaiter().GetResult();
        var body = resp.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
        {
            string err = body;
            try { err = JsonNode.Parse(body)?["error"]?.GetValue<string>() ?? body; } catch { }
            throw new IOException(Friendly(err));
        }
        return string.IsNullOrWhiteSpace(body) ? new JsonObject() : JsonNode.Parse(body);
    }

    /// <summary>Runs a long operation as an rclone job so it can be cancelled and report progress.</summary>
    public static void RunJob(string method, Dictionary<string, object> args, CancellationToken ct, Action<long> bytesDelta = null)
    {
        args["_async"] = true;
        var id = Call(method, args)["jobid"].GetValue<long>();
        long lastBytes = 0;
        while (true)
        {
            if (ct.IsCancellationRequested)
            {
                try { Call("job/stop", new { jobid = id }); } catch { }
                ct.ThrowIfCancellationRequested();
            }
            Thread.Sleep(150);
            if (bytesDelta != null)
            {
                try
                {
                    var b = Call("core/stats", new { group = $"job/{id}" })?["bytes"]?.GetValue<long>() ?? 0;
                    if (b > lastBytes) { bytesDelta(b - lastBytes); lastBytes = b; }
                }
                catch { }
            }
            var st = Call("job/status", new { jobid = id });
            if (st["finished"]?.GetValue<bool>() == true)
            {
                var err = st["error"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(err)) throw new IOException(Friendly(err));
                return;
            }
        }
    }

    static string Friendly(string err)
    {
        if (err.Contains("directory not found", StringComparison.OrdinalIgnoreCase)) return "Folder not found: " + err;
        if (err.Contains("didn't find section in config file", StringComparison.OrdinalIgnoreCase)) return "Unknown cloud account. Add it in Tools → Cloud accounts. (" + err + ")";
        if (err.Contains("token", StringComparison.OrdinalIgnoreCase) && err.Contains("expired", StringComparison.OrdinalIgnoreCase)) return "Cloud sign-in expired. Reconnect the account in Tools → Cloud accounts. (" + err + ")";
        return err;
    }

    public static void SetBandwidth(int kbps)
    {
        try { Call("core/bwlimit", new { rate = kbps > 0 ? $"{kbps}k" : "off" }); } catch { }
    }

    // ── Accounts ──

    public record Remote(string Name, string Type);

    public static List<Remote> ListRemotes()
    {
        var dump = Call("config/dump") as JsonObject;
        var list = new List<Remote>();
        if (dump == null) return list;
        foreach (var kv in dump)
            list.Add(new Remote(kv.Key, kv.Value?["type"]?.GetValue<string>() ?? "?"));
        return list.OrderBy(r => r.Name).ToList();
    }

    public static void CreateRemote(string name, string type, Dictionary<string, string> parameters) =>
        Call("config/create", new { name, type, parameters, opt = new { obscure = true, nonInteractive = true } });

    public static void DeleteRemote(string name) => Call("config/delete", new { name });

    /// <summary>Starts sign-in for OAuth services (OneDrive, Google Drive, Dropbox, Box, pCloud…). Opens a console; rclone opens the browser.</summary>
    public static Process StartInteractiveCreate(string name, string type)
    {
        var exe = ExePath ?? throw new InvalidOperationException("rclone.exe not found.");
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = true };
        psi.Arguments = $"/c title Connect {name} && echo A browser window will open. Sign in and allow access, then come back here. && echo. && \"{exe}\" config create \"{name}\" {type} && echo. && echo Done. You can close this window. && pause";
        return Process.Start(psi);
    }

    /// <summary>Runs the browser sign-in again for an existing account (expired sign-in, or an account saved with its own client ID).</summary>
    public static Process StartReconnect(string name)
    {
        var exe = ExePath ?? throw new InvalidOperationException("rclone.exe not found.");
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = true };
        psi.Arguments = $"/c title Sign in: {name} && echo If asked a question, just press Enter to accept the default. A browser window will open: sign in and allow access. && echo. && \"{exe}\" config reconnect \"{name}:\" && echo. && echo Done. You can close this window. && pause";
        return Process.Start(psi);
    }

    static readonly HashSet<string> OAuthTypes = new(StringComparer.OrdinalIgnoreCase) { "onedrive", "drive", "dropbox", "box", "pcloud", "googlephotos", "hidrive", "yandex", "zoho", "premiumizeme", "putio", "sharefile", "jottacloud" };

    /// <summary>True if this account uses a browser sign-in but has no saved sign-in yet.</summary>
    public static bool NeedsSignIn(Remote r)
    {
        if (!OAuthTypes.Contains(r.Type)) return false;
        try { return string.IsNullOrWhiteSpace(Call("config/get", new { name = r.Name })?["token"]?.GetValue<string>()); }
        catch { return false; }
    }

    public static Process StartAdvancedConfig()
    {
        var exe = ExePath ?? throw new InvalidOperationException("rclone.exe not found.");
        return Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = true, Arguments = $"/c \"\"{exe}\" config\"" });
    }

    public static List<string> ListFolders(string fs, string remotePath)
    {
        var res = Call("operations/list", new { fs, remote = remotePath ?? "", opt = new { dirsOnly = true, noModTime = true, noMimeType = true } });
        return res["list"]?.AsArray().Select(x => x["Name"].GetValue<string>()).OrderBy(x => x).ToList() ?? new();
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            try { if (_proc != null && !_proc.HasExited) { try { Call("core/quit"); } catch { } if (!_proc.WaitForExit(1500)) _proc.Kill(); } } catch { }
            _proc = null; _http = null;
        }
    }

    // A Windows job object makes sure rclone exits even if Synqra crashes.
    static void TieToThisProcess(Process p)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (_jobHandle == IntPtr.Zero)
            {
                _jobHandle = CreateJobObject(IntPtr.Zero, null);
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE
                int len = Marshal.SizeOf(info);
                var ptr = Marshal.AllocHGlobal(len);
                Marshal.StructureToPtr(info, ptr, false);
                SetInformationJobObject(_jobHandle, 9, ptr, (uint)len);
                Marshal.FreeHGlobal(ptr);
            }
            AssignProcessToJobObject(_jobHandle, p.Handle);
        }
        catch { }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }
}
