using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Synqra.Core;

namespace Synqra.App;

sealed class MainForm : Form
{
    readonly List<SyncJob> _jobs;
    readonly AppSettings _settings;
    readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    readonly ConcurrentDictionary<string, RunInfo> _runInfo = new();
    readonly ConcurrentDictionary<string, DateTime> _lastStart = new();
    readonly AutomationService _automation;
    readonly bool _startHidden;
    bool _reallyExit, _trayHintShown, _logoffDone;

    AnalysisResult _analysis;
    SyncJob _analysisJob;
    string _filter = "all";

    /// <summary>Live numbers for a running job, for the big progress panel.</summary>
    sealed class RunInfo
    {
        public DateTime Started = DateTime.Now;
        public string Phase = "Analyzing";
        public SyncProgress Last;
    }

    // UI
    readonly ListView _jobList = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.None };
    readonly ListView _actions = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, BorderStyle = BorderStyle.None };
    readonly RichTextBox _log = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(250, 250, 250), WordWrap = false };
    readonly FolderPanel _folders = new() { Dock = DockStyle.Top };
    readonly ProgressPanel _progressPanel = new() { Dock = DockStyle.Top, Visible = false };
    readonly Label _summary = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(12, 6, 8, 4), BackColor = Color.FromArgb(241, 245, 249) };
    readonly ToolStrip _filterBar = new() { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 2, 8, 2) };
    readonly Dictionary<string, ToolStripButton> _filterButtons = new();
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready" };
    readonly ToolStripStatusLabel _speed = new() { AutoSize = true };
    readonly ToolStripStatusLabel _autoState = new() { AutoSize = true };
    readonly NotifyIcon _tray = new();
    ToolStripButton _btnAnalyze, _btnSync, _btnStop, _btnEdit, _btnDelete, _btnHistory, _btnAuto, _btnTheme;
    ToolStripMenuItem _miStartup, _miTray, _miPause, _miThemeSystem, _miThemeLight, _miThemeDark;
    Label _jobsTitle, _logTitle;
    ContextMenuStrip _jobMenu, _actMenu, _trayMenu;
    readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 1000 };

    int Px(int v) => (int)(v * DeviceDpi / 96f);

    public MainForm(bool startHidden)
    {
        _startHidden = startHidden;
        _jobs = Storage.LoadJobs();
        _settings = Storage.LoadSettings();

        Text = "Synqra by ClickOnPC.com: free file sync & backup";
        Icon = AppIcon.Get();
        Font = new Font("Segoe UI", 9f);
        Size = new Size(1280, 800);
        MinimumSize = new Size(960, 600);
        StartPosition = FormStartPosition.CenterScreen;

        BuildUi();
        Theme.Attach(this);
        ApplyTheme();
        Theme.Changed += ApplyTheme;
        RefreshJobs();
        if (_jobs.Count > 0) _jobList.Items[0].Selected = true;
        UpdateButtons();

        _automation = new AutomationService(() => _jobs, id => _running.ContainsKey(id), () => _running.Count, () => _settings.MaxParallelAutoJobs,
            req => RunJob(req.Job, interactive: false, analyzeOnly: req.Action == AutoAction.Analyze, why: req.Reason + (req.Attempt > 0 ? $", attempt {req.Attempt + 1}" : "")),
            paused: !_settings.AutoRunEnabled);
        _automation.Changed += () => BeginInvoke(() => { foreach (var j in _jobs) UpdateJobRow(j); });
        UpdateAutoButton();
        _uiTimer.Tick += (_, _) => { foreach (var j in _jobs) UpdateJobRow(j); UpdateProgressPanel(); };
        _uiTimer.Start();
        FormClosing += OnClosing;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Stop();
            else if (e.KeyCode == Keys.F4) ToggleAutoRun();
        };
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
        mFile.DropDownItems.Add("&New job…", Icons.Plain("plus", Icons.Blue, 16), (_, _) => NewJob());
        mFile.DropDownItems.Add("&Import jobs…", null, (_, _) => ImportJobs());
        mFile.DropDownItems.Add("&Export jobs…", null, (_, _) => ExportJobs());
        mFile.DropDownItems.Add(new ToolStripSeparator());
        mFile.DropDownItems.Add("E&xit", null, (_, _) => ExitApp());
        var mJob = new ToolStripMenuItem("&Job");
        mJob.DropDownItems.Add(new ToolStripMenuItem("&Analyze (preview)", Icons.Plain("search", Icons.Sky, 16), (_, _) => Analyze(), Keys.F5));
        mJob.DropDownItems.Add(new ToolStripMenuItem("&Sync now", Icons.Plain("sync", Icons.Green, 16), (_, _) => Sync(), Keys.F6));
        mJob.DropDownItems.Add("Sync &all jobs", null, (_, _) => SyncAll());
        mJob.DropDownItems.Add("S&top (Esc)", Icons.Plain("stop", Icons.Red, 16), (_, _) => Stop());
        mJob.DropDownItems.Add(new ToolStripSeparator());
        mJob.DropDownItems.Add("&Options…", Icons.Plain("gear", Icons.Slate, 16), (_, _) => EditJob());
        mJob.DropDownItems.Add("A&uto options…", Icons.Plain("clock", Icons.Red, 16), (_, _) => EditJob("Auto"));
        mJob.DropDownItems.Add("D&uplicate", null, (_, _) => DuplicateJob());
        mJob.DropDownItems.Add("&Delete", Icons.Plain("trash", Icons.Slate, 16), (_, _) => DeleteJob());
        mJob.DropDownItems.Add(new ToolStripSeparator());
        mJob.DropDownItems.Add("&History / Restore…", Icons.Plain("history", Icons.Purple, 16), (_, _) => History());
        mJob.DropDownItems.Add("Open &left folder", null, (_, _) => OpenFolder(true));
        mJob.DropDownItems.Add("Open &right folder", null, (_, _) => OpenFolder(false));
        mJob.DropDownItems.Add("Open job &log", null, (_, _) => OpenLog());
        var mTools = new ToolStripMenuItem("&Tools");
        MigrateStartup();
        _miStartup = new ToolStripMenuItem("Start with &Windows (in the tray)", null, (_, _) => ToggleStartup()) { Checked = IsStartupEnabled() };
        _miTray = new ToolStripMenuItem("Keep running in the tray when &closed", null, (_, _) => { _settings.MinimizeToTray = !_settings.MinimizeToTray; _miTray.Checked = _settings.MinimizeToTray; Storage.SaveSettings(_settings); }) { Checked = _settings.MinimizeToTray };
        _miPause = new ToolStripMenuItem("&AutoRun: run jobs automatically", null, (_, _) => ToggleAutoRun()) { ShortcutKeys = Keys.F4 };
        var miNotify = new ToolStripMenuItem("Show &notifications for automatic syncs") { Checked = _settings.NotifyOnAutoSync };
        miNotify.Click += (_, _) => { _settings.NotifyOnAutoSync = !_settings.NotifyOnAutoSync; miNotify.Checked = _settings.NotifyOnAutoSync; Storage.SaveSettings(_settings); };
        var miParallel = new ToolStripMenuItem("Automatic jobs at the same &time");
        foreach (var n in new[] { 1, 2, 3, 4 })
        {
            var it = new ToolStripMenuItem(n == 1 ? "1 (one after another)" : n.ToString()) { Checked = _settings.MaxParallelAutoJobs == n, Tag = n };
            it.Click += (_, _) => { _settings.MaxParallelAutoJobs = n; Storage.SaveSettings(_settings); foreach (ToolStripMenuItem x in miParallel.DropDownItems) x.Checked = (int)x.Tag == n; };
            miParallel.DropDownItems.Add(it);
        }
        var mTheme = new ToolStripMenuItem("T&heme");
        _miThemeSystem = new ToolStripMenuItem("&Match Windows", null, (_, _) => SetTheme("System"));
        _miThemeLight = new ToolStripMenuItem("&Light", null, (_, _) => SetTheme("Light"));
        _miThemeDark = new ToolStripMenuItem("&Dark", null, (_, _) => SetTheme("Dark"));
        mTheme.DropDownItems.AddRange(new ToolStripItem[] { _miThemeSystem, _miThemeLight, _miThemeDark });
        mTools.DropDownItems.AddRange(new ToolStripItem[] { mTheme, new ToolStripSeparator(), _miPause, miParallel, miNotify, new ToolStripSeparator(), _miStartup, _miTray, new ToolStripSeparator() });
        mTools.DropDownItems.Add("&Cloud accounts (OneDrive, Google Drive, Dropbox, Nextcloud…)", Icons.Plain("cloud", Icons.Sky, 16), (_, _) => { using var cf = new CloudAccountsForm(); cf.ShowDialog(this); });
        mTools.DropDownItems.Add("Open &data folder (jobs, logs)", null, (_, _) => { Directory.CreateDirectory(Storage.DataDir); Process.Start("explorer.exe", Storage.DataDir); });
        var mHelp = new ToolStripMenuItem("&Help");
        mHelp.DropDownItems.Add("&Quick guide", null, (_, _) => Welcome());
        mHelp.DropDownItems.Add("&Command line", null, (_, _) => MessageBox.Show(this,
            "Synqra.exe --run \"Job name\"     run one job without a window\nSynqra.exe --run-all              run every job\nAdd --force to proceed past a safety stop.\nSynqra.exe --minimized            start in the tray\n\nExit codes: 0 OK · 1 errors · 2 safety stop · 3 job not found\n\nUse these with Windows Task Scheduler for runs while you're logged out.",
            "Command line", MessageBoxButtons.OK, MessageBoxIcon.Information));
        mHelp.DropDownItems.Add(new ToolStripMenuItem("&User guide", Icons.Plain("info", Icons.Sky, 16), (_, _) => { using var af = new AboutForm("Getting started"); af.ShowDialog(this); }, Keys.F1));
        mHelp.DropDownItems.Add("Visit ClickOnPC.com", null, (_, _) => { try { Process.Start(new ProcessStartInfo(AboutForm.PublisherUrl) { UseShellExecute = true }); } catch { } });
        mHelp.DropDownItems.Add(new ToolStripSeparator());
        mHelp.DropDownItems.Add("&About Synqra", null, (_, _) => { using var af = new AboutForm(); af.ShowDialog(this); });
        menu.Items.AddRange(new ToolStripItem[] { mFile, mJob, mTools, mHelp });

        // Toolbar: big round icons with the label underneath
        int big = Px(34);
        var tool = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), BackColor = Color.White, ImageScalingSize = new Size(big, big), RenderMode = ToolStripRenderMode.System };
        ToolStripButton B(string text, string tip, EventHandler click, string glyph, Color c)
        {
            var b = new ToolStripButton(text, Icons.Badge(glyph, c, big), click)
            { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, TextImageRelation = TextImageRelation.ImageAboveText, Padding = new Padding(8, 2, 8, 2), AutoSize = true };
            tool.Items.Add(b);
            return b;
        }
        B("New Job", "Create a sync or backup job", (_, _) => NewJob(), "plus", Icons.Blue);
        tool.Items.Add(new ToolStripSeparator());
        _btnAnalyze = B("Analyze", "Preview what will change (F5)", (_, _) => Analyze(), "search", Icons.Sky);
        _btnSync = B("Sync", "Run the selected job now (F6)", (_, _) => Sync(), "sync", Icons.Green);
        _btnStop = B("Stop", "Stop the running job (Esc)", (_, _) => Stop(), "x", Icons.Red);
        tool.Items.Add(new ToolStripSeparator());
        _btnAuto = B("AutoRun ON", "Turn automatic runs on or off for all jobs (F4)", (_, _) => ToggleAutoRun(), "autorun", Icons.Purple);
        _btnEdit = B("Options", "Job options: folders, filters, Auto schedule, versions, limits, scripts", (_, _) => EditJob(), "gear", Icons.Slate);
        _btnHistory = B("History", "Bring back old or deleted versions", (_, _) => History(), "history", Icons.Indigo);
        _btnDelete = B("Delete", "Remove the job (your files are not touched)", (_, _) => DeleteJob(), "trash", Icons.Gray);
        _btnTheme = new ToolStripButton { Alignment = ToolStripItemAlignment.Right, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, TextImageRelation = TextImageRelation.ImageAboveText, Padding = new Padding(8, 2, 8, 2) };
        _btnTheme.Click += (_, _) => SetTheme(Theme.Current.Dark ? "Light" : "Dark");
        tool.Items.Add(_btnTheme);

        // Job list with status icons
        _jobList.Columns.Add("Job", 160); _jobList.Columns.Add("Status", 200);
        _jobList.Resize += (_, _) => { if (_jobList.Columns.Count == 2) _jobList.Columns[1].Width = Math.Max(120, _jobList.ClientSize.Width - _jobList.Columns[0].Width - 2); };
        _jobList.SelectedIndexChanged += (_, _) => { ShowSelectedJob(); UpdateButtons(); };
        _jobList.DoubleClick += (_, _) => EditJob();
        Theme.SetRowIcons(_jobList, Px(28), (it, col) => col == 0 && it.Tag is SyncJob j ? JobIcon(j) : null);
        var jobMenu = _jobMenu = new ContextMenuStrip();
        jobMenu.Items.Add("Analyze", Icons.Plain("search", Icons.Sky, 16), (_, _) => Analyze());
        jobMenu.Items.Add("Sync now", Icons.Plain("sync", Icons.Green, 16), (_, _) => Sync());
        jobMenu.Items.Add("Options…", Icons.Plain("gear", Icons.Slate, 16), (_, _) => EditJob());
        jobMenu.Items.Add("Auto options…", Icons.Plain("clock", Icons.Red, 16), (_, _) => EditJob("Auto"));
        jobMenu.Items.Add("Duplicate", null, (_, _) => DuplicateJob());
        jobMenu.Items.Add("History / Restore…", Icons.Plain("history", Icons.Purple, 16), (_, _) => History());
        jobMenu.Items.Add("Delete", Icons.Plain("trash", Icons.Slate, 16), (_, _) => DeleteJob());
        _jobList.ContextMenuStrip = jobMenu;
        _jobsTitle = new Label { Text = "ALL JOBS", Dock = DockStyle.Top, Height = 28, Padding = new Padding(10, 8, 0, 0), Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Color.FromArgb(100, 116, 139), BackColor = Color.White };
        var leftPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        leftPanel.Controls.Add(_jobList); leftPanel.Controls.Add(_jobsTitle);

        // Filter buttons: All / Right / Left / Deletes / Conflicts, with counts
        ToolStripButton F(string key, string text, string glyph, Color c)
        {
            var b = new ToolStripButton(text, Icons.Plain(glyph, c, Px(16))) { CheckOnClick = false, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, Padding = new Padding(6, 2, 6, 2), Tag = key };
            b.Click += (_, _) => { _filter = key; if (_analysis != null) ShowAnalysis(_analysis); UpdateFilterButtons(); };
            _filterBar.Items.Add(b); _filterButtons[key] = b;
            return b;
        }
        F("all", "All", "sync", Icons.Slate);
        F("right", "To Right", "arrowright", Icons.Green);
        F("left", "To Left", "arrowleft", Icons.Blue);
        F("delete", "Deletes", "x", Icons.Red);
        F("move", "Moves", "move", Icons.Slate);
        F("conflict", "Conflicts", "warning", Icons.Amber);
        _filterBar.ImageScalingSize = new Size(Px(16), Px(16));

        // Actions list with direction and file-type icons
        _actions.Columns.Add("Action", 175); _actions.Columns.Add("File", 430); _actions.Columns.Add("Size", 85, HorizontalAlignment.Right); _actions.Columns.Add("Why", 300);
        _actions.Resize += (_, _) => FitColumns();
        _actions.ItemChecked += (_, e) => { if (e.Item.Tag is SyncAction a) { a.Enabled = e.Item.Checked; UpdateSummary(); } };
        Theme.SetRowIcons(_actions, Px(22), (it, col) => it.Tag is SyncAction a ? col == 0 ? ActionIcon(a) : col == 1 ? FileIcons.For(a.Path, a.Kind is ActionKind.MkdirL or ActionKind.MkdirR or ActionKind.RmdirL or ActionKind.RmdirR) : null : null);
        var actMenu = _actMenu = new ContextMenuStrip();
        actMenu.Items.Add("Copy Left to Right", Icons.Plain("arrowright", Icons.Green, 16), (_, _) => Override(ActionKind.CopyLtoR));
        actMenu.Items.Add("Copy Right to Left", Icons.Plain("arrowleft", Icons.Blue, 16), (_, _) => Override(ActionKind.CopyRtoL));
        actMenu.Items.Add("Skip these", null, (_, _) => SetChecked(false));
        actMenu.Items.Add("Include these", Icons.Plain("check", Icons.Green, 16), (_, _) => SetChecked(true));
        actMenu.Items.Add(new ToolStripSeparator());
        actMenu.Items.Add("Show left file in Explorer", null, (_, _) => ShowFile(true));
        actMenu.Items.Add("Show right file in Explorer", null, (_, _) => ShowFile(false));
        _actions.ContextMenuStrip = actMenu;

        _logTitle = new Label { Text = "LOG", Dock = DockStyle.Top, Height = 24, Padding = new Padding(10, 5, 0, 0), Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Color.FromArgb(100, 116, 139), BackColor = Color.FromArgb(250, 250, 250) };
        var logPanel = new Panel { Dock = DockStyle.Fill };
        logPanel.Controls.Add(_log); logPanel.Controls.Add(_logTitle);

        var actionsPanel = new Panel { Dock = DockStyle.Fill };
        actionsPanel.Controls.Add(_actions); actionsPanel.Controls.Add(_filterBar); actionsPanel.Controls.Add(_summary); actionsPanel.Controls.Add(_progressPanel); actionsPanel.Controls.Add(_folders);
        _folders.Height = Px(118); _progressPanel.Height = Px(74);

        var rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5 };
        rightSplit.Panel1.Controls.Add(actionsPanel);
        rightSplit.Panel2.Controls.Add(logPanel);

        var mainSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel1 };
        mainSplit.Panel1.Controls.Add(leftPanel);
        mainSplit.Panel2.Controls.Add(rightSplit);

        var statusStrip = new StatusStrip { BackColor = Color.White };
        statusStrip.Items.AddRange(new ToolStripItem[] { _status, _speed, _autoState });

        Controls.Add(mainSplit);
        Controls.Add(tool);
        Controls.Add(menu);
        Controls.Add(statusStrip);
        MainMenuStrip = menu;

        Load += (_, _) =>
        {
            mainSplit.SplitterDistance = Px(360);
            rightSplit.SplitterDistance = (int)(rightSplit.Height * 0.72);
        };

        // Tray
        _tray.Icon = AppIcon.Get();
        _tray.Text = "Synqra";
        _tray.Visible = true;
        var trayMenu = _trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Open Synqra", null, (_, _) => ShowWindow());
        trayMenu.Items.Add("Sync all jobs now", Icons.Plain("sync", Icons.Green, 16), (_, _) => SyncAll());
        trayMenu.Items.Add("AutoRun on/off", Icons.Plain("autorun", Icons.Purple, 16), (_, _) => ToggleAutoRun());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = trayMenu;
        _tray.DoubleClick += (_, _) => ShowWindow();
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
    }

    Image JobIcon(SyncJob j)
    {
        int s = Px(20);
        if (_running.ContainsKey(j.Id)) return Icons.Plain("sync", Icons.Blue, s);
        if (_automation != null && _automation.IsQueued(j.Id)) return Icons.Plain("clock", Icons.Purple, s);
        if (!j.LastRun.HasValue) return Icons.Plain("ring", Icons.Gray, s);
        if (j.LastResult.StartsWith("OK")) return Icons.Plain("okcircle", Icons.Green, s);
        if (j.LastResult.StartsWith("Stopped")) return Icons.Plain("ring", Icons.Gray, s);
        if (j.LastResult.StartsWith("Errors") || j.LastResult.StartsWith("Error")) return Icons.Plain("errcircle", Icons.Red, s);
        return Icons.Plain("warning", Icons.Amber, s);
    }

    Image ActionIcon(SyncAction a)
    {
        int s = Px(16);
        if (a.Error != null) return Icons.Plain("errcircle", Icons.Red, s);
        if (a.Done) return Icons.Plain("check", Icons.Green, s);
        return a.Kind switch
        {
            ActionKind.CopyLtoR => Icons.Plain("arrowright", Icons.Green, s),
            ActionKind.CopyRtoL => Icons.Plain("arrowleft", Icons.Blue, s),
            ActionKind.DeleteL or ActionKind.DeleteR => Icons.Plain("x", Icons.Red, s),
            ActionKind.MoveL or ActionKind.MoveR => Icons.Plain("move", Icons.Slate, s),
            ActionKind.MkdirL or ActionKind.MkdirR => Icons.Plain("folderplus", Icons.Amber, s),
            ActionKind.RmdirL or ActionKind.RmdirR => Icons.Plain("folderminus", Icons.Red, s),
            ActionKind.KeepBoth => Icons.Plain("twoway", Icons.Amber, s),
            _ => Icons.Plain("warning", Icons.Amber, s),
        };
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
            var it = new ListViewItem(new[] { j.Name, JobStatus(j) }) { Tag = j, ForeColor = Theme.Current.Text };
            if (j.Id == sel) it.Selected = true;
            _jobList.Items.Add(it);
        }
        _jobList.EndUpdate();
    }

    string JobName(string id) => _jobs.FirstOrDefault(x => x.Id == id)?.Name;

    string JobStatus(SyncJob j)
    {
        if (_running.ContainsKey(j.Id)) return (_runInfo.TryGetValue(j.Id, out var ri) ? ri.Phase : "Running") + "…";
        if (_automation?.WaitReason(j) is { } wait) return "⏳ " + wait;
        var last = j.LastRun.HasValue ? Ago(j.LastRun.Value) : "Never run";
        var parts = new List<string> { last };
        if (j.Auto.AnyTrigger && _settings.AutoRunEnabled && _automation?.NextRun(j) is { } next) parts.Add("next " + When(next));
        else if (j.Auto.AnyTrigger) parts.Add(j.Auto.Describe(JobName));
        return string.Join(" · ", parts);
    }

    static string When(DateTime t)
    {
        var now = DateTime.Now;
        if (t <= now.AddSeconds(30)) return "now";
        if (t.Date == now.Date) return t.ToString("t");
        if (t.Date == now.Date.AddDays(1)) return "tomorrow " + t.ToString("t");
        return t.ToString("ddd MMM d, t");
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return t.ToString("t");
        return t.ToString("MMM d");
    }

    void UpdateJobRow(SyncJob j)
    {
        foreach (ListViewItem it in _jobList.Items)
            if (it.Tag == j)
            {
                var s = JobStatus(j);
                if (it.SubItems[0].Text != j.Name) it.SubItems[0].Text = j.Name;
                if (it.SubItems[1].Text != s) it.SubItems[1].Text = s;
                _jobList.Invalidate(it.Bounds);
            }
    }

    void ShowSelectedJob()
    {
        var j = SelectedJob;
        if (j == null)
        {
            _folders.Title = "Create a job to get started: click New Job."; _folders.Subtitle = ""; _folders.LeftSide = _folders.RightSide = null; _folders.Invalidate();
            _summary.Text = ""; _actions.Items.Clear(); UpdateFilterButtons(); UpdateProgressPanel(); return;
        }
        _folders.Title = j.Name;
        var auto = j.Auto.Describe(JobName);
        _folders.Subtitle = j.ModeDescription + (auto.Length > 0 ? "   ·   Auto: " + auto : "");
        _folders.Mode = j.Mode; _folders.NeedLeft = _folders.NeedRight = 0;
        _folders.LeftSide = new SideInfo { Caption = "LEFT", Path = j.LeftPath, Detail = "Checking…" };
        _folders.RightSide = new SideInfo { Caption = "RIGHT", Path = j.RightPath, Detail = "Checking…" };
        _folders.Invalidate();
        ProbeFolders(j);
        if (_analysisJob?.Id == j.Id && _analysis != null) ShowAnalysis(_analysis);
        else
        {
            _actions.Items.Clear();
            _summary.BackColor = Theme.Current.InfoBar;
            _summary.Text = j.LastRun.HasValue ? $"Last run {j.LastRun:g}: {j.LastResult}" : "Press Analyze to preview changes, or Sync to run now.";
            UpdateFilterButtons();
        }
        UpdateProgressPanel();
    }

    async void ProbeFolders(SyncJob j)
    {
        var lt = Task.Run(() => SideInfo.Probe("LEFT", j.LeftPath));
        var rt = Task.Run(() => SideInfo.Probe("RIGHT", j.RightPath));
        await Task.WhenAny(Task.WhenAll(lt, rt), Task.Delay(8000));
        if (SelectedJob?.Id != j.Id) return;
        if (lt.IsCompletedSuccessfully) _folders.LeftSide = lt.Result;
        if (rt.IsCompletedSuccessfully) _folders.RightSide = rt.Result;
        _folders.Invalidate();
    }

    void UpdateButtons()
    {
        var j = SelectedJob;
        bool has = j != null, running = has && _running.ContainsKey(j.Id);
        _btnAnalyze.Enabled = has && !running; _btnSync.Enabled = has && !running; _btnStop.Enabled = running;
        _btnEdit.Enabled = has && !running; _btnDelete.Enabled = has && !running; _btnHistory.Enabled = has;
    }

    void ToggleAutoRun()
    {
        _settings.AutoRunEnabled = !_settings.AutoRunEnabled;
        Storage.SaveSettings(_settings);
        _automation.Paused = !_settings.AutoRunEnabled;
        UpdateAutoButton();
        SetStatus(_settings.AutoRunEnabled ? "AutoRun is on: jobs run on their own triggers." : "AutoRun is off: no job runs automatically until you turn it back on (F4).");
    }

    void UpdateAutoButton()
    {
        bool on = _settings.AutoRunEnabled;
        _btnAuto.Text = on ? "AutoRun ON" : "AutoRun OFF";
        _btnAuto.Image = Icons.Badge(on ? "autorun" : "pause", on ? Icons.Purple : Icons.Gray, Px(34));
        _miPause.Checked = on;
        _autoState.Text = on ? "AutoRun ON" : "AutoRun OFF";
        _autoState.Image = Icons.Plain(on ? "autorun" : "pause", on ? Icons.Purple : Icons.Gray, Px(16));
        foreach (var j in _jobs) UpdateJobRow(j);
    }

    // ───────────────────────────── Job CRUD ─────────────────────────────

    void NewJob()
    {
        var job = new SyncJob { Name = $"Job {_jobs.Count + 1}" };
        using var f = new JobEditorForm(job, true, _jobs);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _jobs.Add(job);
        SaveJobs();
        RefreshJobs();
        foreach (ListViewItem it in _jobList.Items) it.Selected = it.Tag == job;
        Log($"Created job '{job.Name}'. Press Analyze to preview, or Sync to run.");
    }

    void EditJob(string page = null)
    {
        var j = SelectedJob;
        if (j == null || _running.ContainsKey(j.Id)) return;
        var copy = j.Clone();
        using var f = new JobEditorForm(copy, false, _jobs, page);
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
        foreach (var other in _jobs) if (other.Auto.AfterJobId == j.Id) other.Auto.AfterJobId = null;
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
            foreach (var j in list) { j.Id = Guid.NewGuid().ToString("N"); j.LastRun = null; j.LastResult = ""; j.Auto ??= new AutoOptions(); j.Auto.AfterJobId = null; _jobs.Add(j); }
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

    /// <summary>Runs one job. Returns false if it failed (used for automatic retries).</summary>
    async Task<bool> RunJob(SyncJob job, bool interactive, bool analyzeOnly, string why = null)
    {
        if (!_running.TryAdd(job.Id, new CancellationTokenSource())) return true;
        var cts = _running[job.Id];
        var info = _runInfo[job.Id] = new RunInfo();
        _lastStart[job.Id] = info.Started;
        var opt = job.Auto;
        if (opt.MaxRunMinutes > 0) cts.CancelAfter(TimeSpan.FromMinutes(opt.MaxRunMinutes));
        UpdateJobRow(job); UpdateButtons(); UpdateProgressPanel();
        var engine = new SyncEngine();
        engine.Log += m => BeginInvoke(() => Log(m));
        engine.Progress += p => BeginInvoke(() => ShowProgress(job, p));
        if (why != null) Log($"[auto] '{job.Name}' starting ({why})");
        string outcome = null;
        bool hadWork = false, failed = false, ok = true, synced = false, timedOut = false;
        SyncResult result = null;
        AnalysisResult a = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(opt.PreCommand))
            {
                info.Phase = "Running pre-analyze program";
                Log($"'{job.Name}': running before-analyze program: {opt.PreCommand}");
                var code = await RunCommand(opt.PreCommand, job, null, null, cts.Token);
                if (code != 0) throw new InvalidOperationException($"The before-analyze program exited with code {code}, so the job was stopped.");
            }

            bool reuse = interactive && !analyzeOnly && _analysisJob?.Id == job.Id && _analysis != null && (DateTime.Now - _analysis.Created).TotalMinutes < 30;
            if (reuse) a = _analysis;
            else
            {
                info.Phase = "Analyzing";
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
                if (!interactive)
                {
                    int changes = a.Actions.Count(x => x.Enabled && x.Kind != ActionKind.Conflict);
                    job.LastResult = changes == 0 ? "OK: analyzed, in sync" : $"Analyzed: {a.Summary()}";
                    job.LastRun = DateTime.Now;
                    if (changes > 0 && WantNotify(job, false, true)) Notify($"'{job.Name}' has changes to sync", a.Summary() + ". Open Synqra to review and sync.", ToolTipIcon.Info);
                }
                if (!string.IsNullOrWhiteSpace(opt.AnalyzeCommand))
                {
                    Log($"'{job.Name}': running after-analyze program: {opt.AnalyzeCommand}");
                    try
                    {
                        var code = await RunCommand(opt.AnalyzeCommand, job, null, a.Summary(), cts.Token, a);
                        if (code != 0) Log($"⚠ '{job.Name}': the after-analyze program exited with code {code}.");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log($"! '{job.Name}': after-analyze program: {ex.Message}"); }
                }
                return true;
            }

            if (!interactive && opt.MaxChangedPercent > 0)
            {
                int total = Math.Max(1, Math.Max(a.Left.Entries.Count, a.Right.Entries.Count));
                int changing = a.Actions.Count(x => x.Enabled && (x.IsCopy || x.IsDelete || x.Kind is ActionKind.MoveL or ActionKind.MoveR));
                if (changing * 100.0 / total > opt.MaxChangedPercent)
                {
                    job.LastResult = $"Paused: {changing:N0} of {total:N0} files would change (limit {opt.MaxChangedPercent}%); open Synqra to review";
                    job.LastRun = DateTime.Now;
                    Log($"⚠ '{job.Name}': {changing:N0} of {total:N0} files would change, more than the {opt.MaxChangedPercent}% limit for automatic syncs. Review and press Sync.");
                    if (WantNotify(job, true, true)) Notify($"'{job.Name}' needs review", $"{changing:N0} files would change, more than the {opt.MaxChangedPercent}% limit for automatic syncs.", ToolTipIcon.Warning);
                    return true;
                }
            }

            if (a.SafetyTripped)
            {
                if (!interactive)
                {
                    job.LastResult = "Safety stop: too many deletions; open Synqra to review";
                    if (WantNotify(job, true, true)) Notify($"'{job.Name}' paused for safety", a.SafetyMessage.Split('\n')[0] + " Open Synqra to review.", ToolTipIcon.Warning);
                    return true;
                }
                if (MessageBox.Show(this, a.SafetyMessage + "\n\nDo you really want to continue?", "Safety check", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    SetStatus("Sync cancelled by safety check. Review the list, uncheck what you don't want, then Sync.");
                    return true;
                }
            }

            synced = true;
            int todo = a.Actions.Count(x => x.Enabled && !x.Done && x.Kind != ActionKind.Conflict);
            if (todo == 0)
            {
                job.LastResult = "OK: already in sync";
                SetStatus($"'{job.Name}' is already in sync.");
                if (interactive) Log($"'{job.Name}': nothing to do, everything is in sync.");
                if (!interactive && WantNotify(job, false, false)) Notify($"'{job.Name}' is in sync", "Nothing needed copying.", ToolTipIcon.Info);
            }
            else
            {
                hadWork = true;
                if (job.WaitBeforeSyncSec > 0 && !reuse)
                {
                    info.Phase = $"Waiting {job.WaitBeforeSyncSec}s before syncing";
                    UpdateProgressPanel();
                    await Task.Delay(TimeSpan.FromSeconds(job.WaitBeforeSyncSec), cts.Token);
                }
                info.Phase = "Syncing";
                result = await Task.Run(() => engine.Execute(job, a, cts.Token));
                timedOut = result.Cancelled && opt.MaxRunMinutes > 0 && !interactive;
                failed = result.Failed > 0;
                ok = !failed;
                outcome = result.ToString();
                job.LastResult = (failed ? "Errors: " : "OK: ") + result;
                SetStatus($"'{job.Name}': {result}");
                if (_analysisJob?.Id == job.Id) RefreshActionRows();
                if (!interactive && WantNotify(job, failed, result.Copied + result.Deleted + result.Moved > 0))
                    Notify(failed ? $"'{job.Name}' finished with errors" : $"'{job.Name}' synced", result.ToString(), failed ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            job.LastRun = DateTime.Now;
        }
        catch (OperationCanceledException)
        {
            // A stop (by you, or by the time limit) is not a failure, so it is not retried.
            job.LastResult = "Stopped";
            Log($"'{job.Name}' stopped.");
            SetStatus("Stopped.");
        }
        catch (Exception ex)
        {
            ok = false; failed = true;
            job.LastResult = "Error: " + ex.Message;
            job.LastRun = DateTime.Now;
            Log($"! '{job.Name}': {ex.Message}");
            SetStatus($"'{job.Name}': {ex.Message}");
            if (interactive) MessageBox.Show(this, ex.Message, job.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (WantNotify(job, true, true) && !opt.OnFolderConnect) Notify($"'{job.Name}' could not run", ex.Message, ToolTipIcon.Warning);
        }
        finally
        {
            _running.TryRemove(job.Id, out _);
            _runInfo.TryRemove(job.Id, out _);
            cts.Dispose();
            _speed.Text = "";
            if (!analyzeOnly || !interactive) Storage.SaveJobs(_jobs);
            UpdateJobRow(job); UpdateButtons(); UpdateProgressPanel();
            if (hadWork && outcome != null && SelectedJob?.Id == job.Id && _analysisJob?.Id == job.Id) { _summary.BackColor = failed ? Theme.Current.ErrorBar : Theme.Current.OkBar; _summary.Text = (failed ? "⚠ Finished with errors (red rows): " : "✓ Done: ") + outcome; }
            if (!interactive && opt.ClearListAfterRun && _analysisJob?.Id == job.Id)
            {
                _analysis = null; _analysisJob = null;
                if (SelectedJob?.Id == job.Id) ShowSelectedJob();
            }
            if (timedOut) Log($"⚠ '{job.Name}' reached its {opt.MaxRunMinutes}-minute limit and was stopped.");
        }

        if (!analyzeOnly) _automation?.JobFinished(job, ok, synced);
        if (!analyzeOnly && synced) AfterRun(job, interactive, ok, result, a);
        return ok;
    }

    bool WantNotify(SyncJob job, bool problem, bool changed) => job.Auto.Notify switch
    {
        NotifyMode.Never => false,
        NotifyMode.ErrorsOnly => problem,
        NotifyMode.ChangesAndErrors => problem || changed,
        NotifyMode.Always => true,
        _ => _settings.NotifyOnAutoSync && (problem || changed),
    };

    async void AfterRun(SyncJob job, bool interactive, bool ok, SyncResult r, AnalysisResult a)
    {
        var opt = job.Auto;
        if (!string.IsNullOrWhiteSpace(opt.PostCommand))
        {
            bool problems = !ok || (a?.Actions.Any(x => x.Kind == ActionKind.Conflict) ?? false);
            if (!opt.PostOnlyOnErrors || problems)
            {
                Log($"'{job.Name}': running after-job program: {opt.PostCommand}");
                try
                {
                    var code = await RunCommand(opt.PostCommand, job, r, ok ? "OK" : "ERRORS", CancellationToken.None, a);
                    if (code != 0) Log($"⚠ '{job.Name}': the after-job program exited with code {code}.");
                }
                catch (Exception ex) { Log($"! '{job.Name}': after-job program: {ex.Message}"); }
            }
        }
        if (opt.AfterRun != PowerAction.Nothing && (!opt.AfterRunOnlyIfOk || ok) && (!opt.AfterRunAutoOnly || !interactive))
        {
            if (_running.Count > 0) { Log($"'{job.Name}': skipped {opt.AfterRun} because another job is still running."); return; }
            using var f = new PowerCountdownForm(opt.AfterRun, job.Name);
            if (!Visible) ShowWindow();
            if (f.ShowDialog(this) == DialogResult.OK) DoPower(opt.AfterRun);
            else Log($"'{job.Name}': {opt.AfterRun} cancelled.");
        }
    }

    /// <summary>
    /// Runs a before/after program with %VARIABLES% filled in. Returns its exit code (0 when skipped or not waited for).
    /// Prefixes: "errors:" runs it only when there were errors or conflicts; "nowait:" doesn't wait for it.
    /// </summary>
    async Task<int> RunCommand(string command, SyncJob job, SyncResult r, string result, CancellationToken ct, AnalysisResult a = null)
    {
        bool onlyErrors = false, noWait = false;
        command = command.Trim();
        while (true)
        {
            if (command.StartsWith("errors:", StringComparison.OrdinalIgnoreCase)) { onlyErrors = true; command = command[7..].TrimStart(); }
            else if (command.StartsWith("nowait:", StringComparison.OrdinalIgnoreCase)) { noWait = true; command = command[7..].TrimStart(); }
            else break;
        }
        int conflicts = a?.Actions.Count(x => x.Kind == ActionKind.Conflict) ?? 0;
        int errors = r?.Failed ?? 0;
        if (onlyErrors && errors == 0 && conflicts == 0) return 0;
        int changed = a?.Actions.Count(x => x.Enabled && x.Kind != ActionKind.Conflict) ?? (r == null ? 0 : r.Copied + r.Deleted + r.Moved + r.Folders);
        var start = _runInfo.TryGetValue(job.Id, out var ri) ? ri.Started : _lastStart.GetValueOrDefault(job.Id, DateTime.Now);
        var cmd = command
            .Replace("%JOBNAME%", job.Name).Replace("%RESULT%", result ?? job.LastResult ?? "")
            .Replace("%LOGPATH%", Storage.LogFileFor(job))
            .Replace("%LF_ACT%", PathResolver.Resolve(job.LeftPath) ?? job.LeftPath).Replace("%RF_ACT%", PathResolver.Resolve(job.RightPath) ?? job.RightPath)
            .Replace("%LF%", job.LeftPath).Replace("%RF%", job.RightPath)
            .Replace("%CHANGED%", changed.ToString()).Replace("%ERRORS%", errors.ToString()).Replace("%CONFLICTS%", conflicts.ToString())
            .Replace("%SYNCCHG%", r == null ? "0" : (r.Copied + r.Deleted + r.Moved).ToString())
            .Replace("%SYNCOK%", r == null ? "0" : (r.Copied + r.Deleted + r.Moved + r.Folders).ToString())
            .Replace("%TSTART%", start.ToString("yyyy-MM-dd HH:mm:ss")).Replace("%TFINISH%", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            .Replace("%TELAPSED%", ((int)Math.Ceiling((DateTime.Now - start).TotalMinutes)).ToString());
        var psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi);
        if (noWait) return 0;
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }

    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

    void DoPower(PowerAction a)
    {
        Log($"Power action: {a}");
        switch (a)
        {
            case PowerAction.Sleep: SetSuspendState(false, false, false); break;
            case PowerAction.Hibernate: SetSuspendState(true, false, false); break;
            case PowerAction.ShutDown: Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
        }
    }

    void ShowProgress(SyncJob job, SyncProgress p)
    {
        if (_runInfo.TryGetValue(job.Id, out var ri)) ri.Last = p;
        if (p.Phase.StartsWith("Scanning")) SetStatus($"{job.Name}: {p.Phase.ToLower()}… {p.ItemsDone:N0} items");
        else if (p.Phase == "Syncing")
        {
            SetStatus($"{job.Name}: {p.ItemsDone:N0}/{p.ItemsTotal:N0}  {Util.FormatBytes(p.BytesDone)} of {Util.FormatBytes(p.BytesTotal)}");
            _speed.Text = p.BytesPerSecond > 0 ? $"{Util.FormatBytes((long)p.BytesPerSecond)}/s" : "";
        }
        if (SelectedJob?.Id == job.Id) UpdateProgressPanel();
    }

    void UpdateProgressPanel()
    {
        var j = SelectedJob;
        if (j == null || !_runInfo.TryGetValue(j.Id, out var ri)) { if (_progressPanel.Visible) _progressPanel.Visible = false; return; }
        var p = ri.Last;
        var el = DateTime.Now - ri.Started;
        string E(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        if (ri.Phase == "Syncing" && p != null && p.Phase == "Syncing")
        {
            int pct = p.BytesTotal > 0 ? (int)(p.BytesDone * 100 / p.BytesTotal) : p.ItemsTotal > 0 ? p.ItemsDone * 100 / p.ItemsTotal : 0;
            _progressPanel.Indeterminate = false; _progressPanel.Percent = pct;
            _progressPanel.Headline = $"{pct}% Syncing: {p.ItemsDone:N0} of {p.ItemsTotal:N0} items";
            var remain = p.BytesPerSecond > 0 && p.BytesTotal > p.BytesDone ? E(TimeSpan.FromSeconds((p.BytesTotal - p.BytesDone) / p.BytesPerSecond)) : "--:--:--";
            _progressPanel.RightText = $"Elapsed {E(el)}    Remaining {remain}    Average {(p.BytesPerSecond > 0 ? Util.FormatBytes((long)p.BytesPerSecond) + "/s" : "-")}";
            _progressPanel.Detail = $"{Util.FormatBytes(p.BytesDone)} of {Util.FormatBytes(p.BytesTotal)}    {p.Current}";
        }
        else
        {
            _progressPanel.Indeterminate = true;
            _progressPanel.Headline = p != null && p.Phase.StartsWith("Scanning") ? $"{ri.Phase}: {p.Phase.ToLower()}" : ri.Phase + "…";
            _progressPanel.RightText = $"Elapsed {E(el)}";
            _progressPanel.Detail = p != null && p.Phase.StartsWith("Scanning") ? $"{p.ItemsDone:N0} items scanned" : "";
        }
        if (!_progressPanel.Visible) _progressPanel.Visible = true;
        _progressPanel.Invalidate();
    }

    // ───────────────────────────── Sign-out / shutdown ─────────────────────────────

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(IntPtr hWnd, string reason);
    [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(IntPtr hWnd);

    protected override void WndProc(ref Message m)
    {
        const int WM_QUERYENDSESSION = 0x11;
        if (m.Msg == WM_QUERYENDSESSION && !_logoffDone && _settings.AutoRunEnabled)
        {
            var jobs = _jobs.Where(j => j.Auto.OnLogoff && !_running.ContainsKey(j.Id)).ToList();
            if (jobs.Count > 0)
            {
                _logoffDone = true;
                ShutdownBlockReasonCreate(Handle, $"Synqra is syncing before you sign out ({string.Join(", ", jobs.Select(j => j.Name))})");
                try { RunLogoffJobs(jobs); }
                finally { ShutdownBlockReasonDestroy(Handle); }
            }
        }
        base.WndProc(ref m);
    }

    /// <summary>Syncs the sign-out jobs right away, on this thread, while Windows waits.</summary>
    void RunLogoffJobs(List<SyncJob> jobs)
    {
        foreach (var job in jobs)
        {
            var eng = new SyncEngine();
            try
            {
                var r = Task.Run(() =>
                {
                    var a = eng.Analyze(job, CancellationToken.None);
                    if (a.SafetyTripped) return null;
                    return eng.Execute(job, a, CancellationToken.None);
                }).GetAwaiter().GetResult();
                job.LastResult = r == null ? "Safety stop at sign-out: too many deletions" : (r.Failed > 0 ? "Errors: " : "OK: ") + r;
            }
            catch (Exception ex) { job.LastResult = "Error at sign-out: " + ex.Message; }
            job.LastRun = DateTime.Now;
        }
        Storage.SaveJobs(_jobs);
    }

    // ───────────────────────────── Analysis view ─────────────────────────────

    bool _filling;

    bool PassesFilter(SyncAction a) => _filter switch
    {
        "right" => a.Kind is ActionKind.CopyLtoR or ActionKind.MkdirR,
        "left" => a.Kind is ActionKind.CopyRtoL or ActionKind.MkdirL,
        "delete" => a.Kind is ActionKind.DeleteL or ActionKind.DeleteR or ActionKind.RmdirL or ActionKind.RmdirR,
        "move" => a.Kind is ActionKind.MoveL or ActionKind.MoveR,
        "conflict" => a.Kind is ActionKind.Conflict or ActionKind.KeepBoth,
        _ => true
    };

    void ShowAnalysis(AnalysisResult a)
    {
        _filling = true;
        _actions.BeginUpdate();
        _actions.Items.Clear();
        const int max = 20000;
        var shown = a.Actions.Where(PassesFilter).ToList();
        foreach (var act in shown.Take(max))
            _actions.Items.Add(MakeRow(act));
        _actions.EndUpdate();
        _filling = false;
        UpdateSummary(prefix: shown.Count > max ? $"Showing first {max:N0} of {shown.Count:N0}. " : "");
        if (a.SafetyTripped)
        {
            _summary.BackColor = Theme.Current.WarnBar;
            _summary.Text = "⚠ " + a.SafetyMessage.Split('\n')[0] + "  " + _summary.Text;
        }
        _folders.NeedRight = a.Actions.Where(x => x.Enabled && x.Kind == ActionKind.CopyLtoR).Sum(x => x.Size);
        _folders.NeedLeft = a.Actions.Where(x => x.Enabled && x.Kind == ActionKind.CopyRtoL).Sum(x => x.Size);
        _folders.Invalidate();
        UpdateFilterButtons();
    }

    void UpdateFilterButtons()
    {
        var acts = _analysis != null && _analysisJob?.Id == SelectedJob?.Id ? _analysis.Actions : new List<SyncAction>();
        int C(string key) { var old = _filter; _filter = key; int n = acts.Count(PassesFilter); _filter = old; return n; }
        var names = new Dictionary<string, string> { ["all"] = "All", ["right"] = "To Right", ["left"] = "To Left", ["delete"] = "Deletes", ["move"] = "Moves", ["conflict"] = "Conflicts" };
        foreach (var (key, b) in _filterButtons)
        {
            int n = C(key);
            b.Text = $"{names[key]} ({n:N0})";
            b.Checked = key == _filter;
            b.Visible = key == "all" || n > 0 || key == _filter;
        }
        _filterBar.Visible = acts.Count > 0;
    }

    ListViewItem MakeRow(SyncAction act)
    {
        var label = act.KindLabel;
        if (label.Length > 3 && !char.IsLetter(label[0])) label = label[1..].TrimStart();
        var it = new ListViewItem(new[] { label, act.DisplayPath, act.Size > 0 ? Util.FormatBytes(act.Size) : "", act.Error != null ? "FAILED: " + act.Error : act.Done ? "✓ " + act.Reason : act.Reason })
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
            _actions.Items[i] = MakeRow(act);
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
        UpdateFilterButtons();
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
            "2. Choose a job type:\n" +
            "     • Two-way sync: keep both folders the same.\n" +
            "     • Backup: copy new and changed files left → right, never delete.\n" +
            "     • Mirror: make the right an exact copy of the left.\n" +
            "3. Click  Analyze  to preview every change. Uncheck anything you don't want, or right-click to change direction.\n" +
            "4. Click  Sync.\n\n" +
            "Overwritten and deleted files are kept in a hidden .synqra\\history folder. Use History to get them back.\n" +
            "On the Auto page of a job's Options you can run it in real time, on a timer or schedule, when a drive is plugged in, at start-up, at sign-out, or after another job.",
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
        _uiTimer.Dispose();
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
        _summary.BackColor = p.InfoBar; _summary.ForeColor = p.Text;
        _jobsTitle.BackColor = p.Window; _jobsTitle.ForeColor = p.Muted;
        _logTitle.BackColor = p.LogBack; _logTitle.ForeColor = p.Muted;
        _jobList.Parent.BackColor = p.Window;
        _log.BackColor = p.LogBack; _log.ForeColor = p.Text;
        _folders.Invalidate(); _progressPanel.Invalidate();
        Theme.Menu(_jobMenu); Theme.Menu(_actMenu); Theme.Menu(_trayMenu);
        _miThemeSystem.Checked = Theme.Mode == "System";
        _miThemeLight.Checked = Theme.Mode == "Light";
        _miThemeDark.Checked = Theme.Mode == "Dark";
        _btnTheme.Text = p.Dark ? "Light mode" : "Dark mode";
        var oldImg = _btnTheme.Image;
        using (var glyph = Theme.ThemeGlyph(sun: p.Dark, p.Dark ? Color.FromArgb(250, 204, 21) : Color.FromArgb(71, 85, 105)))
            _btnTheme.Image = new Bitmap(glyph, Px(34), Px(34));
        oldImg?.Dispose();
        _btnTheme.ToolTipText = "Switch between light and dark (Tools → Theme also has Match Windows)";
        if (_analysis != null && _analysisJob?.Id == SelectedJob?.Id) { RefreshActionRows(); UpdateSummary(); }
        foreach (ListViewItem it in _jobList.Items) it.ForeColor = p.Text;
    }
}

/// <summary>"Shutting down in 60 seconds" with a Cancel button.</summary>
sealed class PowerCountdownForm : Form
{
    int _left = 60;
    public PowerCountdownForm(PowerAction action, string job)
    {
        Text = "Synqra"; Icon = AppIcon.Get(); Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen; TopMost = true;
        ClientSize = new Size(440, 150);
        string verb = action switch { PowerAction.Sleep => "go to sleep", PowerAction.Hibernate => "hibernate", _ => "shut down" };
        var label = new Label { Dock = DockStyle.Fill, Padding = new Padding(16), TextAlign = ContentAlignment.MiddleLeft };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100, Height = 32 };
        var now = new Button { Text = "Do it now", Width = 100, Height = 32 };
        now.Click += (_, _) => DialogResult = DialogResult.OK;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(8) };
        bar.Controls.Add(cancel); bar.Controls.Add(now);
        Controls.Add(label); Controls.Add(bar);
        CancelButton = cancel;
        void Update() => label.Text = $"'{job}' finished. The PC will {verb} in {_left} seconds.";
        Update();
        var t = new System.Windows.Forms.Timer { Interval = 1000 };
        t.Tick += (_, _) => { if (--_left <= 0) { t.Stop(); DialogResult = DialogResult.OK; } else Update(); };
        Shown += (_, _) => t.Start();
        FormClosed += (_, _) => t.Dispose();
        Theme.Attach(this);
    }
}
