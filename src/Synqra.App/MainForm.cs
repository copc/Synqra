using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Win32;
using Synqra.Core;

namespace Synqra.App;

sealed class MainForm : Form
{
    readonly List<SyncJob> _jobs;
    readonly AppSettings _settings;
    readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    readonly AutomationService _automation;
    readonly bool _startHidden;
    bool _reallyExit, _trayHintShown;

    AnalysisResult _analysis;
    SyncJob _analysisJob;

    // UI
    readonly ListView _jobList = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.None };
    readonly ListView _actions = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, BorderStyle = BorderStyle.None };
    readonly RichTextBox _log = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(250, 250, 250), WordWrap = false };
    readonly Label _header = new() { Dock = DockStyle.Top, Height = 76, Padding = new Padding(12, 8, 8, 4), Font = new Font("Segoe UI", 9.5f), AutoEllipsis = true, BackColor = Color.White };
    readonly Label _summary = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(12, 6, 8, 4), BackColor = Color.FromArgb(241, 245, 249) };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready" };
    readonly ToolStripStatusLabel _speed = new() { AutoSize = true };
    readonly ToolStripProgressBar _progress = new() { Width = 220, Visible = false };
    readonly NotifyIcon _tray = new();
    ToolStripButton _btnAnalyze, _btnSync, _btnStop, _btnEdit, _btnDelete, _btnHistory;
    ToolStripMenuItem _miStartup, _miTray, _miPause, _miThemeSystem, _miThemeLight, _miThemeDark;
    ToolStripButton _btnTheme;
    Label _jobsTitle, _logTitle;
    ContextMenuStrip _jobMenu, _actMenu, _trayMenu;

    public MainForm(bool startHidden)
    {
        _startHidden = startHidden;
        _jobs = Storage.LoadJobs();
        _settings = Storage.LoadSettings();

        Text = "Synqra by ClickOnPC.com: free file sync & backup";
        Icon = AppIcon.Get();
        Font = new Font("Segoe UI", 9f);
        Size = new Size(1200, 760);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;

        BuildUi();
        Theme.Attach(this);
        ApplyTheme();
        Theme.Changed += ApplyTheme;
        RefreshJobs();
        if (_jobs.Count > 0) _jobList.Items[0].Selected = true;
        UpdateButtons();

        _automation = new AutomationService(() => _jobs, id => _running.ContainsKey(id), (job, why) => _ = RunJob(job, interactive: false, analyzeOnly: false, why: why));
        FormClosing += OnClosing;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Stop(); };
        Shown += (_, _) => { if (_jobs.Count == 0) Welcome(); };
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden && !IsHandleCreated) { CreateHandle(); value = false; }
        base.SetVisibleCore(value);
    }

    // ───────────────────────────── Layout ─────────────────────────────

    void BuildUi()
    {
        // Menu
        var menu = new MenuStrip { BackColor = Color.White };
        var mFile = new ToolStripMenuItem("&File");
        mFile.DropDownItems.Add("&New job…", null, (_, _) => NewJob());
        mFile.DropDownItems.Add("&Import jobs…", null, (_, _) => ImportJobs());
        mFile.DropDownItems.Add("&Export jobs…", null, (_, _) => ExportJobs());
        mFile.DropDownItems.Add(new ToolStripSeparator());
        mFile.DropDownItems.Add("E&xit", null, (_, _) => ExitApp());
        var mJob = new ToolStripMenuItem("&Job");
        mJob.DropDownItems.Add(new ToolStripMenuItem("&Analyze (preview)", null, (_, _) => Analyze(), Keys.F5));
        mJob.DropDownItems.Add(new ToolStripMenuItem("&Sync now", null, (_, _) => Sync(), Keys.F6));
        mJob.DropDownItems.Add("Sync &all jobs", null, (_, _) => SyncAll());
        mJob.DropDownItems.Add("S&top (Esc)", null, (_, _) => Stop());
        mJob.DropDownItems.Add(new ToolStripSeparator());
        mJob.DropDownItems.Add("&Edit…", null, (_, _) => EditJob());
        mJob.DropDownItems.Add("D&uplicate", null, (_, _) => DuplicateJob());
        mJob.DropDownItems.Add("&Delete", null, (_, _) => DeleteJob());
        mJob.DropDownItems.Add(new ToolStripSeparator());
        mJob.DropDownItems.Add("&History / Restore…", null, (_, _) => History());
        mJob.DropDownItems.Add("Open &left folder", null, (_, _) => OpenFolder(true));
        mJob.DropDownItems.Add("Open &right folder", null, (_, _) => OpenFolder(false));
        mJob.DropDownItems.Add("Open job &log", null, (_, _) => OpenLog());
        var mTools = new ToolStripMenuItem("&Tools");
        MigrateStartup();
        _miStartup = new ToolStripMenuItem("Start with &Windows (in the tray)", null, (_, _) => ToggleStartup()) { Checked = IsStartupEnabled() };
        _miTray = new ToolStripMenuItem("Keep running in the tray when &closed", null, (_, _) => { _settings.MinimizeToTray = !_settings.MinimizeToTray; _miTray.Checked = _settings.MinimizeToTray; Storage.SaveSettings(_settings); }) { Checked = _settings.MinimizeToTray };
        _miPause = new ToolStripMenuItem("&Pause automatic syncing", null, (_, _) => { _automation.Paused = !_automation.Paused; _miPause.Checked = _automation.Paused; SetStatus(_automation.Paused ? "Automatic syncing paused" : "Automatic syncing resumed"); });
        var miNotify = new ToolStripMenuItem("Show &notifications for automatic syncs") { Checked = _settings.NotifyOnAutoSync };
        miNotify.Click += (_, _) => { _settings.NotifyOnAutoSync = !_settings.NotifyOnAutoSync; miNotify.Checked = _settings.NotifyOnAutoSync; Storage.SaveSettings(_settings); };
        var mTheme = new ToolStripMenuItem("T&heme");
        _miThemeSystem = new ToolStripMenuItem("&Match Windows", null, (_, _) => SetTheme("System"));
        _miThemeLight = new ToolStripMenuItem("&Light", null, (_, _) => SetTheme("Light"));
        _miThemeDark = new ToolStripMenuItem("&Dark", null, (_, _) => SetTheme("Dark"));
        mTheme.DropDownItems.AddRange(new ToolStripItem[] { _miThemeSystem, _miThemeLight, _miThemeDark });
        mTools.DropDownItems.AddRange(new ToolStripItem[] { mTheme, new ToolStripSeparator(), _miStartup, _miTray, miNotify, _miPause, new ToolStripSeparator() });
        mTools.DropDownItems.Add("&Cloud accounts (OneDrive, Google Drive, Dropbox, Nextcloud…)", null, (_, _) => { using var cf = new CloudAccountsForm(); cf.ShowDialog(this); });
        mTools.DropDownItems.Add("Open &data folder (jobs, logs)", null, (_, _) => { Directory.CreateDirectory(Storage.DataDir); Process.Start("explorer.exe", Storage.DataDir); });
        var mHelp = new ToolStripMenuItem("&Help");
        mHelp.DropDownItems.Add("&Quick guide", null, (_, _) => Welcome());
        mHelp.DropDownItems.Add("&Command line", null, (_, _) => MessageBox.Show(this,
            "Synqra.exe --run \"Job name\"     run one job without a window\nSynqra.exe --run-all              run every job\nAdd --force to proceed past a safety stop.\nSynqra.exe --minimized            start in the tray\n\nExit codes: 0 OK · 1 errors · 2 safety stop · 3 job not found\n\nUse these with Windows Task Scheduler for runs while you're logged out.",
            "Command line", MessageBoxButtons.OK, MessageBoxIcon.Information));
        mHelp.DropDownItems.Add(new ToolStripMenuItem("&User guide", null, (_, _) => { using var af = new AboutForm("Getting started"); af.ShowDialog(this); }, Keys.F1));
        mHelp.DropDownItems.Add("Visit ClickOnPC.com", null, (_, _) => { try { Process.Start(new ProcessStartInfo(AboutForm.PublisherUrl) { UseShellExecute = true }); } catch { } });
        mHelp.DropDownItems.Add(new ToolStripSeparator());
        mHelp.DropDownItems.Add("&About Synqra", null, (_, _) => { using var af = new AboutForm(); af.ShowDialog(this); });
        menu.Items.AddRange(new ToolStripItem[] { mFile, mJob, mTools, mHelp });

        // Toolbar
        var tool = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 4, 6, 4), BackColor = Color.White, ImageScalingSize = new Size(20, 20), RenderMode = ToolStripRenderMode.System };
        ToolStripButton B(string text, string tip, EventHandler click, Color c)
        {
            var b = new ToolStripButton(text, Glyph(c), click) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, Padding = new Padding(4, 2, 4, 2) };
            tool.Items.Add(b);
            return b;
        }
        B("New Job", "Create a sync or backup job", (_, _) => NewJob(), Color.FromArgb(37, 99, 235));
        _btnEdit = B("Edit", "Edit the selected job", (_, _) => EditJob(), Color.FromArgb(100, 116, 139));
        tool.Items.Add(new ToolStripSeparator());
        _btnAnalyze = B("Analyze", "Preview what will change (F5)", (_, _) => Analyze(), Color.FromArgb(14, 165, 233));
        _btnSync = B("Sync", "Run the selected job now (F6)", (_, _) => Sync(), Color.FromArgb(22, 163, 74));
        _btnStop = B("Stop", "Stop the running job (Esc)", (_, _) => Stop(), Color.FromArgb(220, 38, 38));
        tool.Items.Add(new ToolStripSeparator());
        _btnHistory = B("History / Restore", "Bring back old or deleted versions", (_, _) => History(), Color.FromArgb(147, 51, 234));
        _btnDelete = B("Delete Job", "Remove the job (your files are not touched)", (_, _) => DeleteJob(), Color.FromArgb(148, 163, 184));
        _btnTheme = new ToolStripButton { Alignment = ToolStripItemAlignment.Right, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, Padding = new Padding(6, 2, 6, 2) };
        _btnTheme.Click += (_, _) => SetTheme(Theme.Current.Dark ? "Light" : "Dark");
        tool.Items.Add(_btnTheme);

        // Job list
        _jobList.Columns.Add("Job", 150); _jobList.Columns.Add("Status", 185);
        _jobList.Resize += (_, _) => { if (_jobList.Columns.Count == 2) _jobList.Columns[1].Width = Math.Max(120, _jobList.ClientSize.Width - _jobList.Columns[0].Width - 2); };
        _jobList.SelectedIndexChanged += (_, _) => { ShowSelectedJob(); UpdateButtons(); };
        _jobList.DoubleClick += (_, _) => EditJob();
        var jobMenu = _jobMenu = new ContextMenuStrip();
        jobMenu.Items.Add("Analyze", null, (_, _) => Analyze());
        jobMenu.Items.Add("Sync now", null, (_, _) => Sync());
        jobMenu.Items.Add("Edit…", null, (_, _) => EditJob());
        jobMenu.Items.Add("Duplicate", null, (_, _) => DuplicateJob());
        jobMenu.Items.Add("History / Restore…", null, (_, _) => History());
        jobMenu.Items.Add("Delete", null, (_, _) => DeleteJob());
        _jobList.ContextMenuStrip = jobMenu;
        _jobsTitle = new Label { Text = "JOBS", Dock = DockStyle.Top, Height = 28, Padding = new Padding(10, 8, 0, 0), Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Color.FromArgb(100, 116, 139), BackColor = Color.White };
        var leftPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        leftPanel.Controls.Add(_jobList); leftPanel.Controls.Add(_jobsTitle);

        // Actions list
        _actions.Columns.Add("Action", 165); _actions.Columns.Add("File", 430); _actions.Columns.Add("Size", 80, HorizontalAlignment.Right); _actions.Columns.Add("Why", 300);
        _actions.Resize += (_, _) => FitColumns();
        _actions.ItemChecked += (_, e) => { if (e.Item.Tag is SyncAction a) { a.Enabled = e.Item.Checked; UpdateSummary(); } };
        var actMenu = _actMenu = new ContextMenuStrip();
        actMenu.Items.Add("→  Copy Left to Right", null, (_, _) => Override(ActionKind.CopyLtoR));
        actMenu.Items.Add("←  Copy Right to Left", null, (_, _) => Override(ActionKind.CopyRtoL));
        actMenu.Items.Add("Skip these", null, (_, _) => SetChecked(false));
        actMenu.Items.Add("Include these", null, (_, _) => SetChecked(true));
        actMenu.Items.Add(new ToolStripSeparator());
        actMenu.Items.Add("Show left file in Explorer", null, (_, _) => ShowFile(true));
        actMenu.Items.Add("Show right file in Explorer", null, (_, _) => ShowFile(false));
        _actions.ContextMenuStrip = actMenu;

        _logTitle = new Label { Text = "LOG", Dock = DockStyle.Top, Height = 24, Padding = new Padding(10, 5, 0, 0), Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Color.FromArgb(100, 116, 139), BackColor = Color.FromArgb(250, 250, 250) };
        var logPanel = new Panel { Dock = DockStyle.Fill };
        logPanel.Controls.Add(_log); logPanel.Controls.Add(_logTitle);

        var actionsPanel = new Panel { Dock = DockStyle.Fill };
        actionsPanel.Controls.Add(_actions); actionsPanel.Controls.Add(_summary); actionsPanel.Controls.Add(_header);

        var rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5 };
        rightSplit.Panel1.Controls.Add(actionsPanel);
        rightSplit.Panel2.Controls.Add(logPanel);

        var mainSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel1 };
        mainSplit.Panel1.Controls.Add(leftPanel);
        mainSplit.Panel2.Controls.Add(rightSplit);

        var statusStrip = new StatusStrip { BackColor = Color.White };
        statusStrip.Items.AddRange(new ToolStripItem[] { _status, _speed, _progress });

        Controls.Add(mainSplit);
        Controls.Add(tool);
        Controls.Add(menu);
        Controls.Add(statusStrip);
        MainMenuStrip = menu;

        Load += (_, _) =>
        {
            mainSplit.SplitterDistance = 340;
            rightSplit.SplitterDistance = (int)(rightSplit.Height * 0.68);
        };

        // Tray
        _tray.Icon = AppIcon.Get();
        _tray.Text = "Synqra";
        _tray.Visible = true;
        var trayMenu = _trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Open Synqra", null, (_, _) => ShowWindow());
        trayMenu.Items.Add("Sync all jobs now", null, (_, _) => SyncAll());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = trayMenu;
        _tray.DoubleClick += (_, _) => ShowWindow();
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
    }

    static Bitmap Glyph(Color c)
    {
        var b = new Bitmap(20, 20);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var br = new SolidBrush(c);
        g.FillEllipse(br, 3, 3, 14, 14);
        return b;
    }

    // ───────────────────────────── Job list ─────────────────────────────

    SyncJob SelectedJob => _jobList.SelectedItems.Count > 0 ? (SyncJob)_jobList.SelectedItems[0].Tag : null;

    void RefreshJobs()
    {
        var sel = SelectedJob?.Id;
        _jobList.BeginUpdate();
        _jobList.Items.Clear();
        foreach (var j in _jobs)
        {
            var it = new ListViewItem(new[] { j.Name, JobStatus(j) }) { Tag = j };
            if (j.Id == sel) it.Selected = true;
            _jobList.Items.Add(it);
        }
        _jobList.EndUpdate();
    }

    string JobStatus(SyncJob j)
    {
        if (_running.ContainsKey(j.Id)) return "Running…";
        var auto = new List<string>();
        if (j.RealTime) auto.Add("real-time");
        if (j.IntervalMinutes > 0) auto.Add($"every {j.IntervalMinutes}m");
        if (j.OnDriveConnect) auto.Add("on connect");
        var last = j.LastRun.HasValue ? (j.LastResult.StartsWith("OK") ? "✓ " : "⚠ ") + Ago(j.LastRun.Value) : "Never run";
        return auto.Count > 0 ? $"{last} · {string.Join(", ", auto)}" : last;
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return t.ToString("h:mm tt");
        return t.ToString("MMM d");
    }

    void UpdateJobRow(SyncJob j)
    {
        foreach (ListViewItem it in _jobList.Items)
            if (it.Tag == j) { it.SubItems[0].Text = j.Name; it.SubItems[1].Text = JobStatus(j); }
    }

    void ShowSelectedJob()
    {
        var j = SelectedJob;
        if (j == null) { _header.Text = "Create a job to get started: File → New job."; _summary.Text = ""; _actions.Items.Clear(); return; }
        _header.Text = $"{j.Name}   ·   {j.ModeDescription}\nLeft:    {j.LeftPath}\nRight:  {j.RightPath}";
        if (_analysisJob?.Id == j.Id && _analysis != null) ShowAnalysis(_analysis);
        else
        {
            _actions.Items.Clear();
            _summary.Text = j.LastRun.HasValue ? $"Last run {j.LastRun:g}: {j.LastResult}" : "Press Analyze to preview changes, or Sync to run now.";
        }
    }

    void UpdateButtons()
    {
        var j = SelectedJob;
        bool has = j != null, running = has && _running.ContainsKey(j.Id);
        _btnAnalyze.Enabled = has && !running; _btnSync.Enabled = has && !running; _btnStop.Enabled = running;
        _btnEdit.Enabled = has && !running; _btnDelete.Enabled = has && !running; _btnHistory.Enabled = has;
    }

    // ───────────────────────────── Job CRUD ─────────────────────────────

    void NewJob()
    {
        var job = new SyncJob { Name = $"Job {_jobs.Count + 1}" };
        using var f = new JobEditorForm(job, true);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _jobs.Add(job);
        SaveJobs();
        RefreshJobs();
        foreach (ListViewItem it in _jobList.Items) it.Selected = it.Tag == job;
        Log($"Created job '{job.Name}'. Press Analyze to preview, or Sync to run.");
    }

    void EditJob()
    {
        var j = SelectedJob;
        if (j == null || _running.ContainsKey(j.Id)) return;
        var copy = j.Clone();
        using var f = new JobEditorForm(copy, false);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _jobs[_jobs.IndexOf(j)] = copy;
        if (_analysisJob?.Id == copy.Id) { _analysis = null; _analysisJob = null; }
        SaveJobs();
        RefreshJobs();
        ShowSelectedJob();
    }

    void DuplicateJob()
    {
        var j = SelectedJob; if (j == null) return;
        var c = j.Clone(); c.Id = Guid.NewGuid().ToString("N"); c.Name += " (copy)"; c.LastRun = null; c.LastResult = "";
        _jobs.Insert(_jobs.IndexOf(j) + 1, c);
        SaveJobs(); RefreshJobs();
    }

    void DeleteJob()
    {
        var j = SelectedJob;
        if (j == null || _running.ContainsKey(j.Id)) return;
        if (MessageBox.Show(this, $"Delete the job '{j.Name}'?\n\nYour files and saved versions are not touched; only the job settings are removed.", "Delete job", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _jobs.Remove(j);
        Storage.DeleteState(j.Id);
        SaveJobs(); RefreshJobs(); ShowSelectedJob(); UpdateButtons();
    }

    void SaveJobs()
    {
        Storage.SaveJobs(_jobs);
        _automation?.Rebuild();
    }

    void ImportJobs()
    {
        using var d = new OpenFileDialog { Filter = "Synqra jobs (*.json)|*.json" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var list = System.Text.Json.JsonSerializer.Deserialize<List<SyncJob>>(File.ReadAllText(d.FileName), Storage.Json);
            foreach (var j in list) { j.Id = Guid.NewGuid().ToString("N"); j.LastRun = null; j.LastResult = ""; _jobs.Add(j); }
            SaveJobs(); RefreshJobs();
            Log($"Imported {list.Count} job(s).");
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not import: " + ex.Message); }
    }

    void ExportJobs()
    {
        using var d = new SaveFileDialog { Filter = "Synqra jobs (*.json)|*.json", FileName = "Synqra-jobs.json" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(d.FileName, System.Text.Json.JsonSerializer.Serialize(_jobs, Storage.Json));
        Log($"Exported {_jobs.Count} job(s) to {d.FileName}");
    }

    // ───────────────────────────── Running ─────────────────────────────

    void Analyze() { if (SelectedJob is { } j) _ = RunJob(j, interactive: true, analyzeOnly: true); }
    void Sync() { if (SelectedJob is { } j) _ = RunJob(j, interactive: true, analyzeOnly: false); }
    void Stop() { if (SelectedJob is { } j && _running.TryGetValue(j.Id, out var cts)) { cts.Cancel(); SetStatus("Stopping…"); } }

    async void SyncAll()
    {
        foreach (var j in _jobs.ToList()) await RunJob(j, interactive: false, analyzeOnly: false, why: "sync all");
    }

    async Task RunJob(SyncJob job, bool interactive, bool analyzeOnly, string why = null)
    {
        if (!_running.TryAdd(job.Id, new CancellationTokenSource())) return;
        var cts = _running[job.Id];
        UpdateJobRow(job); UpdateButtons();
        var engine = new SyncEngine();
        engine.Log += m => BeginInvoke(() => Log(m));
        engine.Progress += p => BeginInvoke(() => ShowProgress(job, p));
        if (why != null) Log($"[auto] '{job.Name}' starting ({why})");
        string outcome = null;
        bool hadWork = false, failed = false;
        try
        {
            AnalysisResult a;
            bool reuse = interactive && !analyzeOnly && _analysisJob?.Id == job.Id && _analysis != null && (DateTime.Now - _analysis.Created).TotalMinutes < 30;
            if (reuse) a = _analysis;
            else
            {
                SetStatus($"Analyzing '{job.Name}'…");
                a = await Task.Run(() => engine.Analyze(job, cts.Token));
            }

            if (interactive || SelectedJob?.Id == job.Id)
            {
                _analysis = a; _analysisJob = job;
                if (SelectedJob?.Id == job.Id) ShowAnalysis(a);
            }

            if (analyzeOnly)
            {
                SetStatus($"'{job.Name}': {a.Summary()}" + (a.SafetyTripped ? "  ⚠ Safety warning, see log" : ""));
                return;
            }

            if (a.SafetyTripped)
            {
                if (!interactive)
                {
                    job.LastResult = "Safety stop: too many deletions; open Synqra to review";
                    Notify($"'{job.Name}' paused for safety", a.SafetyMessage.Split('\n')[0] + " Open Synqra to review.", ToolTipIcon.Warning);
                    return;
                }
                if (MessageBox.Show(this, a.SafetyMessage + "\n\nDo you really want to continue?", "Safety check", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    SetStatus("Sync cancelled by safety check. Review the list, uncheck what you don't want, then Sync.");
                    return;
                }
            }

            int todo = a.Actions.Count(x => x.Enabled && !x.Done && x.Kind != ActionKind.Conflict);
            if (todo == 0)
            {
                job.LastResult = "OK: already in sync";
                SetStatus($"'{job.Name}' is already in sync.");
                if (interactive) Log($"'{job.Name}': nothing to do, everything is in sync.");
            }
            else
            {
                hadWork = true;
                _progress.Visible = true;
                var r = await Task.Run(() => engine.Execute(job, a, cts.Token));
                failed = r.Failed > 0;
                outcome = r.ToString();
                job.LastResult = (failed ? "Errors: " : "OK: ") + r;
                SetStatus($"'{job.Name}': {r}");
                if (_analysisJob?.Id == job.Id) { RefreshActionRows(); }
                if (!interactive && _settings.NotifyOnAutoSync && (failed || r.Copied + r.Deleted + r.Moved > 0))
                    Notify(failed ? $"'{job.Name}' finished with errors" : $"'{job.Name}' synced", r.ToString(), failed ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            job.LastRun = DateTime.Now;
        }
        catch (OperationCanceledException)
        {
            job.LastResult = "Stopped";
            Log($"'{job.Name}' stopped.");
            SetStatus("Stopped.");
        }
        catch (Exception ex)
        {
            job.LastResult = "Error: " + ex.Message;
            job.LastRun = DateTime.Now;
            Log($"! '{job.Name}': {ex.Message}");
            SetStatus($"'{job.Name}': {ex.Message}");
            if (interactive) MessageBox.Show(this, ex.Message, job.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (_settings.NotifyOnAutoSync && !job.OnDriveConnect) Notify($"'{job.Name}' could not run", ex.Message, ToolTipIcon.Warning);
        }
        finally
        {
            _running.TryRemove(job.Id, out _);
            _automation?.NoteRan(job.Id);
            cts.Dispose();
            _progress.Visible = _running.Count > 0;
            _speed.Text = "";
            if (!analyzeOnly) Storage.SaveJobs(_jobs);
            UpdateJobRow(job); UpdateButtons();
            if (hadWork && outcome != null && SelectedJob?.Id == job.Id && _analysisJob?.Id == job.Id) { _summary.BackColor = failed ? Theme.Current.ErrorBar : Theme.Current.OkBar; _summary.Text = (failed ? "⚠ Finished with errors (red rows): " : "✓ Done: ") + outcome; }
        }
    }

    void ShowProgress(SyncJob job, SyncProgress p)
    {
        if (p.Phase.StartsWith("Scanning"))
        {
            SetStatus($"{job.Name}: {p.Phase.ToLower()}… {p.ItemsDone:N0} items");
            return;
        }
        if (p.Phase != "Syncing") return;
        _progress.Visible = true;
        int pct = p.BytesTotal > 0 ? (int)(p.BytesDone * 100 / p.BytesTotal) : p.ItemsTotal > 0 ? p.ItemsDone * 100 / p.ItemsTotal : 0;
        _progress.Value = Math.Clamp(pct, 0, 100);
        SetStatus($"{job.Name}: {p.ItemsDone:N0}/{p.ItemsTotal:N0}  {Util.FormatBytes(p.BytesDone)} of {Util.FormatBytes(p.BytesTotal)}   {p.Current}");
        _speed.Text = p.BytesPerSecond > 0 ? $"{Util.FormatBytes((long)p.BytesPerSecond)}/s" : "";
    }

    // ───────────────────────────── Analysis view ─────────────────────────────

    bool _filling;

    void ShowAnalysis(AnalysisResult a)
    {
        _filling = true;
        _actions.BeginUpdate();
        _actions.Items.Clear();
        const int max = 20000;
        foreach (var act in a.Actions.Take(max))
            _actions.Items.Add(MakeRow(act));
        _actions.EndUpdate();
        _filling = false;
        UpdateSummary(prefix: a.Actions.Count > max ? $"Showing first {max:N0} of {a.Actions.Count:N0}. " : "");
        if (a.SafetyTripped)
        {
            _summary.BackColor = Theme.Current.WarnBar;
            _summary.Text = "⚠ " + a.SafetyMessage.Split('\n')[0] + "  " + _summary.Text;
        }
    }

    ListViewItem MakeRow(SyncAction act)
    {
        var it = new ListViewItem(new[] { act.KindLabel, act.DisplayPath, act.Size > 0 ? Util.FormatBytes(act.Size) : "", act.Error != null ? "FAILED: " + act.Error : act.Done ? "✓ " + act.Reason : act.Reason })
        { Tag = act, Checked = act.Enabled };
        it.ForeColor = act.Error != null ? Theme.Current.Error
            : act.Done ? Theme.Current.DoneText
            : act.Kind switch
            {
                ActionKind.CopyLtoR => Theme.Current.CopyRight,
                ActionKind.CopyRtoL => Theme.Current.CopyLeft,
                ActionKind.DeleteL or ActionKind.DeleteR or ActionKind.RmdirL or ActionKind.RmdirR => Theme.Current.Delete,
                ActionKind.Conflict or ActionKind.KeepBoth => Theme.Current.Warn,
                _ => Theme.Current.Neutral
            };
        return it;
    }

    void FitColumns()
    {
        if (_actions.Columns.Count < 4) return;
        int used = _actions.Columns[0].Width + _actions.Columns[1].Width + _actions.Columns[2].Width;
        _actions.Columns[3].Width = Math.Max(200, _actions.ClientSize.Width - used - 4);
    }

    void RefreshActionRows()
    {
        _filling = true;
        _actions.BeginUpdate();
        for (int i = 0; i < _actions.Items.Count; i++)
        {
            var act = (SyncAction)_actions.Items[i].Tag;
            var fresh = MakeRow(act);
            _actions.Items[i] = fresh;
        }
        _actions.EndUpdate();
        _filling = false;
    }

    void UpdateSummary(string prefix = "")
    {
        if (_filling || _analysis == null) return;
        _summary.BackColor = Theme.Current.InfoBar;
        _summary.Text = prefix + _analysis.Summary();
    }

    void Override(ActionKind kind)
    {
        if (_analysis == null) return;
        int changed = 0, refused = 0;
        foreach (ListViewItem it in _actions.SelectedItems)
        {
            var a = (SyncAction)it.Tag;
            if (a.Done || a.Kind is ActionKind.MkdirL or ActionKind.MkdirR or ActionKind.RmdirL or ActionKind.RmdirR or ActionKind.MoveL or ActionKind.MoveR) { refused++; continue; }
            var src = kind == ActionKind.CopyLtoR ? _analysis.Left : _analysis.Right;
            if (!src.Entries.TryGetValue(a.Path, out var e) || e.IsDir) { refused++; continue; }
            a.Kind = kind; a.Size = e.Size; a.Enabled = true; a.NewPath = null;
            a.Reason = "Your choice";
            changed++;
        }
        RefreshActionRows();
        UpdateSummary();
        if (refused > 0) SetStatus($"Changed {changed}; {refused} row(s) can't go that direction (the file doesn't exist on that side, or it's a folder/move).");
    }

    void SetChecked(bool on)
    {
        foreach (ListViewItem it in _actions.SelectedItems) it.Checked = on;
    }

    void ShowFile(bool left)
    {
        if (_analysis == null || _actions.SelectedItems.Count == 0) return;
        var a = (SyncAction)_actions.SelectedItems[0].Tag;
        var p = Path.Combine(left ? _analysis.LeftRoot : _analysis.RightRoot, a.Path);
        if (File.Exists(p) || Directory.Exists(p)) Process.Start("explorer.exe", $"/select,\"{p}\"");
        else SetStatus(Backends.IsCloud(left ? _analysis.LeftRoot : _analysis.RightRoot) ? "That side is in the cloud; open it in your browser or the provider's app." : "That file doesn't exist on the " + (left ? "left" : "right") + " side.");
    }

    // ───────────────────────────── Misc ─────────────────────────────

    void History() { if (SelectedJob is { } j) { using var f = new HistoryForm(j); f.ShowDialog(this); } }

    void OpenFolder(bool left)
    {
        var j = SelectedJob; if (j == null) return;
        var p = PathResolver.Resolve(left ? j.LeftPath : j.RightPath);
        if (p != null && Directory.Exists(p)) Process.Start("explorer.exe", p);
        else SetStatus(p != null && Backends.IsCloud(p) ? "That side is a cloud folder: " + p : "Folder not available right now.");
    }

    void OpenLog()
    {
        var j = SelectedJob; if (j == null) return;
        var f = Storage.LogFileFor(j);
        if (File.Exists(f)) Process.Start(new ProcessStartInfo(f) { UseShellExecute = true });
        else SetStatus("No log yet for this job.");
    }

    void Log(string msg)
    {
        if (_log.TextLength > 400_000) { _log.Select(0, 100_000); _log.SelectedText = ""; }
        _log.SelectionStart = _log.TextLength;
        _log.SelectionColor = msg.Contains("FAILED") || msg.StartsWith("!") || msg.Contains("  ! ") ? Theme.Current.Error
            : msg.Contains("⚠") ? Theme.Current.Warn
            : msg.StartsWith("──") ? Theme.Current.LogHeading
            : Theme.Current.Text;
        _log.AppendText($"{DateTime.Now:HH:mm:ss}  {msg}\n");
        _log.ScrollToCaret();
    }

    void SetStatus(string s) => _status.Text = s.Length > 220 ? s[..220] + "…" : s;

    void Notify(string title, string text, ToolTipIcon icon)
    {
        if (!_tray.Visible) return;
        _tray.ShowBalloonTip(5000, title, text.Length > 250 ? text[..250] : text, icon);
    }

    void Welcome()
    {
        MessageBox.Show(this,
            "Welcome to Synqra — free file sync & backup.\n\n" +
            "1. Click  New Job  and pick two folders (a drive, USB stick, NAS, network share, or a OneDrive / Google Drive / Dropbox folder).\n" +
            "2. Choose a mode:\n" +
            "     • Two-way sync: keep both folders the same.\n" +
            "     • Backup: copy new and changed files left → right, never delete.\n" +
            "     • Mirror: make the right an exact copy of the left.\n" +
            "3. Click  Analyze  to preview every change. Uncheck anything you don't want, or right-click to change direction.\n" +
            "4. Click  Sync.\n\n" +
            "Overwritten and deleted files are kept in a hidden .synqra\\history folder. Use History / Restore to get them back.\n" +
            "On the Automation tab you can run jobs on a schedule, in real time, or when a drive is plugged in.",
            "Quick guide", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool IsStartupEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("Synqra") != null;
    }

    /// <summary>If "start with Windows" was turned on under the old name (SyncForge), move it to Synqra and point it at this exe.</summary>
    static void MigrateStartup()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k?.GetValue("SyncForge") == null) return;
            k.DeleteValue("SyncForge", false);
            k.SetValue("Synqra", $"\"{Environment.ProcessPath}\" --minimized");
        }
        catch { }
    }

    void ToggleStartup()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (IsStartupEnabled()) k.DeleteValue("Synqra", false);
        else k.SetValue("Synqra", $"\"{Environment.ProcessPath}\" --minimized");
        _miStartup.Checked = IsStartupEnabled();
    }

    void ShowWindow()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (!_reallyExit && _settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!_trayHintShown) { _trayHintShown = true; Notify("Synqra is still running", "Automatic syncs keep working from the tray. Right-click the icon to exit.", ToolTipIcon.Info); }
            return;
        }
        if (_running.Count > 0 && e.CloseReason == CloseReason.UserClosing &&
            MessageBox.Show(this, "A sync is running. Stop it and exit?", "Synqra", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            e.Cancel = true; _reallyExit = false; return;
        }
        foreach (var c in _running.Values) c.Cancel();
        _automation.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Rclone.Shutdown();
    }

    void ExitApp() { _reallyExit = true; Close(); }

    // ───────────────────────────── Theme ─────────────────────────────

    void SetTheme(string mode)
    {
        _settings.Theme = mode;
        Storage.SaveSettings(_settings);
        Theme.SetMode(mode, force: true);
    }

    void ApplyTheme()
    {
        var p = Theme.Current;
        _header.BackColor = p.Header; _header.ForeColor = p.Text;
        _summary.BackColor = p.InfoBar; _summary.ForeColor = p.Text;
        _jobsTitle.BackColor = p.Window; _jobsTitle.ForeColor = p.Muted;
        _logTitle.BackColor = p.LogBack; _logTitle.ForeColor = p.Muted;
        _jobList.Parent.BackColor = p.Window;
        _log.BackColor = p.LogBack; _log.ForeColor = p.Text;
        Theme.Menu(_jobMenu); Theme.Menu(_actMenu); Theme.Menu(_trayMenu);
        _miThemeSystem.Checked = Theme.Mode == "System";
        _miThemeLight.Checked = Theme.Mode == "Light";
        _miThemeDark.Checked = Theme.Mode == "Dark";
        _btnTheme.Text = p.Dark ? "Light mode" : "Dark mode";
        var oldImg = _btnTheme.Image; _btnTheme.Image = Theme.ThemeGlyph(sun: p.Dark, p.Dark ? Color.FromArgb(250, 204, 21) : Color.FromArgb(71, 85, 105)); oldImg?.Dispose();
        _btnTheme.ToolTipText = "Switch between light and dark (Tools → Theme also has Match Windows)";
        // Recolor rows for the new palette.
        if (_analysis != null && _analysisJob?.Id == SelectedJob?.Id) { RefreshActionRows(); UpdateSummary(); }
        foreach (ListViewItem it in _jobList.Items) it.ForeColor = p.Text;
    }
}
