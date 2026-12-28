using Synqra.Core;

namespace Synqra.App;

/// <summary>Job options: an icon sidebar on the left and one page per topic.</summary>
sealed class JobEditorForm : Form
{
    public SyncJob Job { get; }
    readonly IReadOnlyList<SyncJob> _allJobs;
    readonly ToolTip _tips = new() { AutoPopDelay = 20000, InitialDelay = 300 };

    // General
    readonly TextBox _name = new(), _left = new(), _right = new(), _include = Multi(), _exclude = Multi();
    readonly RadioButton _twoWay = new() { Text = "Two-way sync", AutoSize = true },
                         _backup = new() { Text = "Backup  (Left → Right, never deletes)", AutoSize = true },
                         _mirror = new() { Text = "Mirror  (Left → Right, exact copy)", AutoSize = true };
    readonly Label _modeHelp = new() { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = SystemColors.GrayText };
    readonly ComboBox _conflict = Combo(260);
    readonly CheckBox _propagate = Check("Sync deletions (a file deleted on one side is deleted on the other)"),
                      _versioning = Check("Keep old and deleted versions (in a hidden .synqra\\history folder)"),
                      _verify = Check("Verify every copy with a SHA-256 checksum (slower, safest)"),
                      _moves = Check("Detect renamed / moved files (move instead of re-copying)"),
                      _timeShift = Check("Ignore whole-hour time shifts (daylight saving, FAT drives)");
    readonly NumericUpDown _keepDays = Num(0, 3650), _safety = Num(0, 100), _threads = Num(1, 32), _bandwidth = Num(0, 10_000_000),
                           _minKB = Num(0, long.MaxValue / 2048), _maxKB = Num(0, long.MaxValue / 2048), _olderDays = Num(0, 36500),
                           _retrySec = Num(0, 3600), _lockMin = Num(0, 1440), _waitSec = Num(0, 3600);
    readonly CheckBox _createMissing = Check("Create the left / right folder if it isn't found (when its drive is there)"),
                      _moveMode = Check("Move mode: delete each file from the left after it is copied (Backup only)"),
                      _exEmpty = Check("Exclude empty folders"), _exHidden = Check("Exclude hidden files and folders"),
                      _exSystem = Check("Exclude system files and folders"), _exTemp = Check("Exclude temporary files and folders"),
                      _freeSpace = Check("Check there is enough free space before copying"),
                      _ctime = Check("Copy file creation time"), _attrs = Check("Copy attributes (read-only, hidden, system, archive)"),
                      _safeCopy = Check("Safe copy: write to a temporary file, then swap it in"),
                      _skipChanged = Check("Don't copy files that changed again between Analyze and Sync"),
                      _clearList = Check("Clear the list of changes after automatic runs");
    readonly RadioButton _linkSkip = new() { Text = "Skip all links", AutoSize = true },
                         _linkFiles = new() { Text = "Copy linked files, skip linked folders (recommended)", AutoSize = true },
                         _linkFollow = new() { Text = "Follow links into folders (drill down)", AutoSize = true },
                         _verHistory = new() { Text = "Keep old and deleted versions in a hidden .synqra\\history folder (multiple versions)", AutoSize = true },
                         _verRecycle = new() { Text = "Send them to the Windows Recycle Bin (local folders; cloud folders use history)", AutoSize = true },
                         _verNone = new() { Text = "Delete them permanently", AutoSize = true };
    readonly TextBox _analyzeCmd = new();

    // Auto: triggers
    readonly CheckBox _onChange = Check("On file change (real-time)"), _onConnect = Check("When folders connect"), _onStart = Check("When Synqra starts"),
                      _periodic = Check("Periodically, every"), _onSchedule = Check("On schedule"), _onLogoff = Check("At sign-out or shutdown"),
                      _afterJob = Check("After another job finishes");
    readonly NumericUpDown _changeDelay = Num(1, 3600, 60), _startDelay = Num(0, 3600, 60), _hours = Num(0, 8760, 60), _minutes = Num(0, 59, 50);
    readonly ComboBox _changeAct = ActCombo(), _connectAct = ActCombo(), _startAct = ActCombo(), _periodAct = ActCombo(), _schedAct = ActCombo(), _afterAct = ActCombo(), _afterWhich = Combo(200);
    readonly Label _schedText = new() { AutoSize = true, Margin = new Padding(3, 7, 8, 3) };
    readonly CheckBox _catchUp = Check("Run missed scheduled times when the PC wakes or Synqra starts"), _afterOk = Check("only if it succeeded");
    CronSchedule _schedule = new();

    // Auto: conditions
    readonly CheckBox _acOnly = Check("Only when the PC is plugged in (not on battery)"), _window = Check("Only between"),
                      _limitChanges = Check("Don't auto-sync if more than"), _retry = Check("If a run fails, retry"), _maxRun = Check("Stop a run that takes longer than");
    readonly TextBox _winStart = TimeBox(), _winEnd = TimeBox();
    readonly NumericUpDown _changePct = Num(1, 100, 55), _retryCount = Num(1, 20, 50), _retryMin = Num(1, 1440, 55), _maxRunMin = Num(1, 10080, 65);

    // Scripts & actions
    readonly TextBox _pre = new(), _post = new();
    readonly CheckBox _postErrors = Check("Only when there were errors or conflicts"), _powerOk = Check("Only if the job finished without errors"), _powerAuto = Check("Only after automatic runs");
    readonly ComboBox _notify = Combo(260), _power = Combo(200);

    readonly Panel _pages = new() { Dock = DockStyle.Fill };
    readonly ListBox _nav = new() { Dock = DockStyle.Left, Width = 190, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 40, IntegralHeight = false };
    readonly List<(string Title, string Icon, Color Color, Panel Page)> _sections = new();

    public JobEditorForm(SyncJob job, bool isNew, IReadOnlyList<SyncJob> allJobs = null, string startPage = null)
    {
        Job = job;
        _allJobs = allJobs ?? Array.Empty<SyncJob>();
        Text = isNew ? "New Job" : $"[{job.Name}] Options";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1020, 720);
        MinimumSize = new Size(900, 600);
        ShowInTaskbar = false;
        MinimizeBox = false;
        Icon = AppIcon.Get();

        _conflict.Items.AddRange(new object[] { "Newer file wins (loser kept in history)", "Keep both (rename one copy)", "Left always wins", "Right always wins", "Ask me (skip until I choose)" });
        _notify.Items.AddRange(new object[] { "Use the program setting (Tools menu)", "Never", "Only on errors and conflicts", "On changes and errors", "After every run" });
        _power.Items.AddRange(new object[] { "Do nothing", "Sleep", "Hibernate", "Shut down" });
        foreach (var j in _allJobs.Where(x => x.Id != job.Id)) _afterWhich.Items.Add(new JobItem(j));

        AddSection("General", "gear", Icons.Slate, General());
        AddSection("Filters", "funnel", Icons.Blue, Filters());
        AddSection("Auto", "clock", Icons.Red, Auto());
        AddSection("Analyze", "search", Icons.Sky, AnalyzePage());
        AddSection("Sync", "sync", Icons.Green, SyncPage());
        AddSection("Versions & Safety", "history", Icons.Purple, Safety());
        AddSection("Speed / Limits", "gauge", Icons.Teal, Speed());
        AddSection("Errors / Conflicts", "warning", Icons.Amber, ErrorsPage());
        AddSection("Scripts & Actions", "terminal", Icons.Indigo, Scripts());

        foreach (var s in _sections) { _nav.Items.Add(s.Title); _pages.Controls.Add(s.Page); }
        _nav.DrawItem += DrawNav;
        _nav.SelectedIndexChanged += (_, _) => ShowPage(_nav.SelectedIndex);

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Width = 96, Height = 32 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 96, Height = 32 };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 52, Padding = new Padding(10) };
        var help = new LinkLabel { Text = "Help", AutoSize = true, Margin = new Padding(3, 9, 20, 3) };
        help.LinkClicked += (_, _) => { using var a = new AboutForm(_nav.SelectedIndex == 2 ? "Automation" : "Getting started"); a.ShowDialog(this); };
        bar.Controls.Add(cancel); bar.Controls.Add(ok); bar.Controls.Add(help);
        AcceptButton = ok; CancelButton = cancel;
        var divider = new Panel { Dock = DockStyle.Left, Width = 1, Tag = "divider" };
        Controls.Add(_pages); Controls.Add(divider); Controls.Add(_nav); Controls.Add(bar);
        ok.Click += (_, e) => { if (!Save()) DialogResult = DialogResult.None; };

        LoadJob(job);
        Theme.Attach(this);
        ApplyColors();
        Theme.Changed += OnTheme;
        FormClosed += (_, _) => Theme.Changed -= OnTheme;
        int start = startPage == null ? 0 : Math.Max(0, _sections.FindIndex(s => s.Title == startPage));
        _nav.SelectedIndex = start;
    }

    void OnTheme() { Theme.Apply(this); ApplyColors(); }

    void ApplyColors()
    {
        var p = Theme.Current;
        _nav.BackColor = p.Header; _nav.ForeColor = p.Text;
        foreach (Control c in Controls) if (c.Tag as string == "divider") c.BackColor = p.Border;
        foreach (var s in _sections)
            foreach (Control c in s.Page.Controls)
                if (c is Label l && l.Tag as string == "heading") l.ForeColor = p.Text;
        _nav.Invalidate();
    }

    void AddSection(string title, string icon, Color color, Control content)
    {
        var page = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(18, 8, 8, 0) };
        var heading = new Label { Text = title.Replace("&", "&&"), Dock = DockStyle.Top, Height = 44, Font = new Font("Segoe UI Semibold", 14f), Tag = "heading", TextAlign = ContentAlignment.MiddleLeft };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content); page.Controls.Add(heading);
        _sections.Add((title, icon, color, page));
    }

    void ShowPage(int i)
    {
        for (int k = 0; k < _sections.Count; k++) _sections[k].Page.Visible = k == i;
        _nav.Invalidate();
    }

    void DrawNav(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var p = Theme.Current;
        var s = _sections[e.Index];
        bool sel = e.Index == _nav.SelectedIndex;
        using (var b = new SolidBrush(sel ? p.Selection : p.Header)) e.Graphics.FillRectangle(b, e.Bounds);
        int sz = (int)(24 * DeviceDpi / 96f);
        var img = Icons.Plain(s.Icon, sel ? Color.White : s.Color, sz);
        e.Graphics.DrawImage(img, e.Bounds.X + 14, e.Bounds.Y + (e.Bounds.Height - sz) / 2, sz, sz);
        var r = new Rectangle(e.Bounds.X + 14 + sz + 10, e.Bounds.Y, e.Bounds.Width - sz - 30, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, s.Title, Font, r, sel ? p.SelectionText : p.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    // ───────── pages ─────────

    Control General()
    {
        var t = Table();
        Row(t, "Job name", _name);
        Row(t, "Left folder", PathPicker(_left));
        Row(t, "Right folder", PathPicker(_right));
        Row(t, "", Hint("Either side can be a cloud folder (OneDrive, Google Drive, Dropbox, Nextcloud…): click Cloud…, or type account:Folder. " +
                        "For a USB drive whose letter changes, write [DriveName]\\Folder, e.g. [BACKUP]\\Documents. Network paths like \\\\server\\share work too."));
        var modes = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        modes.Controls.AddRange(new Control[] { _twoWay, _backup, _mirror, _modeHelp });
        foreach (var rb in new[] { _twoWay, _backup, _mirror }) rb.CheckedChanged += (_, _) => UpdateUi();
        Row(t, "Job type", modes);
        Row(t, "", _propagate);
        Row(t, "", _createMissing);
        Row(t, "", Hint("Off by default for two-way jobs, so an unplugged drive is never mistaken for an empty folder."));
        Row(t, "", _moveMode);
        Row(t, "", Hint("Frees space on the left: good for moving camera photos or scans to a NAS. Files are removed only after their copy succeeds."));
        return t;
    }

    Control Filters()
    {
        var t = Table();
        Row(t, "", Hint("One pattern per line. *.bak or node_modules match a name anywhere; Photos/**/*.raw matches a path from the job folder; a trailing slash (cache/) means folders only."));
        Row(t, "Exclude", _exclude);
        Row(t, "Only include", _include);
        Row(t, "", Hint("Leave 'Only include' empty to sync everything that isn't excluded."));
        Row(t, "Min size (KB)", _minKB);
        Row(t, "Max size (KB)", _maxKB);
        Row(t, "Skip files older than (days)", _olderDays);
        Row(t, "", Hint("Size and age limits: 0 = no limit."));
        Row(t, "", _exEmpty);
        Row(t, "", _exHidden);
        Row(t, "", _exSystem);
        Row(t, "", _exTemp);
        Row(t, "", Hint("Hidden, system and temporary are Windows file attributes, so these apply to local and network folders."));
        return t;
    }

    Control AnalyzePage()
    {
        var t = Table();
        var links = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        links.Controls.AddRange(new Control[] { _linkSkip, _linkFiles, _linkFollow });
        Row(t, "Symbolic links and junctions", links);
        Row(t, "", Hint("Following folder links can pull in a lot more than you expect. Loops are detected and skipped."));
        Row(t, "", _moves);
        Row(t, "", _timeShift);
        Row(t, "", _freeSpace);
        Row(t, "", Hint("The folder cards on the main window show the space a sync needs next to each drive's free space."));
        return t;
    }

    Control SyncPage()
    {
        var t = Table();
        Row(t, "", _ctime);
        Row(t, "", _attrs);
        Row(t, "", _safeCopy);
        Row(t, "", _verify);
        Row(t, "", _skipChanged);
        Row(t, "Wait between Analyze and Sync", Flow(_waitSec, Unit("seconds")));
        Row(t, "", Hint("Gives files that are still being saved a moment to settle. Pair it with the option above. Applies when Analyze and Sync run back to back (Sync button, automatic runs)."));
        return t;
    }

    Control ErrorsPage()
    {
        var t = Table();
        Row(t, "Tray notifications", _notify);
        Row(t, "", Hint("Pop-ups for automatic runs of this job."));
        Row(t, "Conflicts", _conflict);
        Row(t, "", Hint("A conflict is a file changed on both sides since the last sync (two-way jobs). With \"newer wins\" the older copy is kept in history, so nothing is lost; \"keep both\" renames one copy instead of replacing it."));
        return t;
    }

    Control Auto()
    {
        var host = new Panel { AutoScroll = true };
        var g = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 0, 12, 8) };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        Section(g, "Run automatically", "Each trigger can run a full Sync, or just Analyze (preview) and notify you.");
        Trigger(g, "sync", Icons.Green, _onChange, Flow(new Label { Text = "Delay", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, _changeDelay, Unit("sec")), _changeAct,
            "Syncs a set number of seconds after the last change, so files that are still being written aren't copied half-done. If changes never stop, it syncs after 5 minutes anyway. Watches local and network folders; for cloud folders, add a timer or schedule.");
        Trigger(g, "plug", Icons.Amber, _onConnect, null, _connectAct, "Runs when both folders become available: a USB drive is plugged in, a network share or NAS comes online, or the VPN connects.");
        Trigger(g, "play", Icons.Blue, _onStart, Flow(new Label { Text = "Delay", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, _startDelay, Unit("sec")), _startAct,
            "Runs each time Synqra starts. Turn on Tools → Start with Windows to make this a \"when I sign in\" trigger.");
        Trigger(g, "clock", Icons.Purple, _periodic, Flow(_hours, Unit("hours"), _minutes, Unit("min")), _periodAct,
            "Runs on a timer counted from the last run, so it carries on correctly after Synqra or the PC restarts. Example: 2 hours 0 min.");
        var configure = new Button { Text = "Configure…", AutoSize = true };
        configure.Click += (_, _) =>
        {
            using var f = new ScheduleForm(_schedule, _name.Text);
            if (f.ShowDialog(this) == DialogResult.OK) { _schedule = f.Result; _onSchedule.Checked = true; UpdateUi(); }
        };
        Trigger(g, "calendar", Icons.Red, _onSchedule, Flow(_schedText, configure), _schedAct,
            "Runs at set times: for example 03:30 every day, weekdays at 12:00, or every 15 minutes. Uses five fields: minute, hour, day of week, day of month and month.");
        AddFull(g, Indent(_catchUp));
        Trigger(g, "power", Icons.Slate, _onLogoff, Hint("Windows waits while Synqra syncs, then signs out or shuts down."), null,
            "Syncs just before you sign out, restart or shut down. Windows shows \"Synqra is syncing before you sign out\" with a Shut down anyway button.");
        Trigger(g, "link", Icons.Teal, _afterJob, Flow(_afterWhich, _afterOk), _afterAct,
            "Chains jobs: for example, after \"Laptop ⇄ NAS\" finishes, run \"NAS → USB backup\".");

        Section(g, "Conditions for automatic runs", "Runs that trigger while a condition isn't met wait in the queue and start as soon as it is.");
        Cond(g, "bolt", _acOnly, null, "On a laptop running on battery, automatic runs wait until you plug in.");
        Cond(g, "clock", _window, Flow(_winStart, Unit("and"), _winEnd), "For example 22:00 and 06:00 keeps big syncs off the network during the work day. Times use the 24-hour clock.");
        Cond(g, "warning", _limitChanges, Flow(_changePct, Unit("% of files would change")),
            "If an automatic run would copy, move or delete more than this share of the files, it stops and asks you to review. (The safety stop for deletions on the Versions & Safety page always applies too.)");
        Cond(g, "sync", _retry, Flow(_retryCount, Unit("times, every"), _retryMin, Unit("min")), "Useful when a NAS or cloud service is briefly unreachable.");
        Cond(g, "stop", _maxRun, Flow(_maxRunMin, Unit("minutes")), "Stops runs that take too long. Applies to manual runs too. Files copied so far are kept.");

        Cond(g, "x", _clearList, null, "After an automatic run, the list of changes on the main window is cleared instead of showing what was copied.");

        Section(g, "Run without the window (unattended)", "Automatic runs happen while Synqra is open or in the system tray. Turn on Tools → Start with Windows to keep them going. The AutoRun button on the toolbar (F4) pauses every job at once.");
        var copyCmd = new Button { Text = "Copy command for Task Scheduler", AutoSize = true };
        copyCmd.Click += (_, _) =>
        {
            Clipboard.SetText($"\"{Environment.ProcessPath}\" --run \"{_name.Text.Trim()}\"");
            copyCmd.Text = "Copied ✓";
        };
        AddFull(g, Flow(RowIcon("terminal", Icons.Slate), copyCmd), 4);
        AddFull(g, Hint("To sync while nobody is signed in, create a task in Windows Task Scheduler, choose \"Run whether user is logged on or not\", and paste this as the program and arguments. Synqra runs the job without a window and exits (exit code 0 = OK)."), 4);
        host.Controls.Add(g);
        return host;
    }

    Control Safety()
    {
        var t = Table();
        var ver = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        ver.Controls.AddRange(new Control[] { _verHistory, _verRecycle, _verNone });
        foreach (var rb in new[] { _verHistory, _verRecycle, _verNone }) rb.CheckedChanged += (_, _) => UpdateUi();
        Row(t, "Deleted and replaced files", ver);
        Row(t, "Clean up history after (days)", _keepDays);
        Row(t, "", Hint("0 = keep forever. Open Job → History / Restore to bring files back."));
        Row(t, "Safety stop at (% deleted)", _safety);
        Row(t, "", Hint("If a sync would delete more than this share of a side's files (and at least 10), Synqra asks first, and automatic runs stop. This protects you when a drive is unplugged or a folder is emptied by mistake. 0 = off."));
        return t;
    }

    Control Speed()
    {
        var t = Table();
        Row(t, "Parallel copies", _threads);
        Row(t, "Bandwidth limit (KB/s)", _bandwidth);
        Row(t, "", Hint("0 = unlimited. Useful for syncing over slow networks or VPNs without hogging them."));
        Row(t, "Retry after a dropped connection", Flow(_retrySec, Unit("seconds")));
        Row(t, "", Hint("A copy that fails because the network, NAS or cloud service dropped out is retried for up to this long. 0 = don't retry."));
        Row(t, "Wait for locked files", Flow(_lockMin, Unit("minutes")));
        Row(t, "", Hint("If another program has a file open and locked, keep trying for up to this long. 0 = skip it and try again next run. (The time limit for a whole run is on the Auto page.)"));
        var reset = new Button { Text = "Forget sync history (next run acts like a first sync)", AutoSize = true };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Synqra will forget what both sides looked like last time. The next run will merge both folders and won't delete anything. Continue?", "Reset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Storage.DeleteState(Job.Id);
        };
        Row(t, "", reset);
        return t;
    }

    Control Scripts()
    {
        var t = Table();
        Row(t, "Before analyze, run", FilePicker(_pre));
        Row(t, "", Hint("A program or script to run first, e.g. to connect a VPN or map a drive. If it fails (exit code other than 0), the job stops."));
        Row(t, "After Analyze only, run", FilePicker(_analyzeCmd));
        Row(t, "", Hint("Runs after an Analyze that isn't followed by a Sync (the Analyze button, or \"Analyze only\" triggers): for example, to tell you what would change."));
        Row(t, "After the job, run", FilePicker(_post));
        Row(t, "", _postErrors);
        var vars = new Label
        {
            AutoSize = true, Font = new Font("Consolas", 8.5f), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8),
            Text = "Start a command with:\n" +
                   "  errors:  run only if there were errors or conflicts\n" +
                   "  nowait:  don't wait for it to finish\n" +
                   "Details you can pass:\n" +
                   "  %JOBNAME%    job name     %RESULT%    OK / ERRORS\n" +
                   "  %LF% %RF%    folders      %LF_ACT% %RF_ACT%  resolved\n" +
                   "  %CHANGED%    to change    %ERRORS%    failed\n" +
                   "  %CONFLICTS%  conflicts    %SYNCOK%    synced OK\n" +
                   "  %TSTART%     start time   %TFINISH%   finish time\n" +
                   "  %TELAPSED%   minutes      %LOGPATH%   log file\n" +
                   "Example:  errors:C:\\Scripts\\alert.cmd \"%JOBNAME%\""
        };
        Row(t, "", vars);
        Row(t, "When finished", _power);
        Row(t, "", _powerOk);
        Row(t, "", _powerAuto);
        Row(t, "", Hint("Shows a 60-second countdown first, so you can cancel."));
        return t;
    }

    void UpdateUi()
    {
        bool two = _twoWay.Checked;
        _conflict.Enabled = two; _propagate.Enabled = two;
        _modeHelp.Text = two ? "New, changed and deleted files flow both ways. Best for keeping two working copies the same (laptop ⇄ desktop, PC ⇄ NAS)."
            : _backup.Checked ? "New and changed files are copied from left to right. Nothing on the right is ever deleted. Overwritten files are kept as versions."
            : "The right becomes an exact copy of the left. Files only on the right are removed (kept in history if versioning is on).";
        _schedText.Text = _schedule.Describe();
        void En(bool on, params Control[] cs) { foreach (var c in cs) c.Enabled = on; }
        En(_onChange.Checked, _changeDelay, _changeAct);
        En(_onConnect.Checked, _connectAct);
        En(_onStart.Checked, _startDelay, _startAct);
        En(_periodic.Checked, _hours, _minutes, _periodAct);
        En(_onSchedule.Checked, _schedAct, _catchUp);
        En(_afterJob.Checked, _afterWhich, _afterOk, _afterAct);
        En(_window.Checked, _winStart, _winEnd);
        En(_limitChanges.Checked, _changePct);
        En(_retry.Checked, _retryCount, _retryMin);
        En(_maxRun.Checked, _maxRunMin);
        En(_power.SelectedIndex > 0, _powerOk, _powerAuto);
        _moveMode.Enabled = _backup.Checked;
        _keepDays.Enabled = !_verNone.Checked;
        _afterJob.Enabled = _afterWhich.Items.Count > 0 || _afterJob.Checked;
    }

    // ───────── load / save ─────────

    void LoadJob(SyncJob j)
    {
        _name.Text = j.Name; _left.Text = j.LeftPath; _right.Text = j.RightPath;
        (j.Mode switch { SyncMode.Backup => _backup, SyncMode.Mirror => _mirror, _ => _twoWay }).Checked = true;
        _conflict.SelectedIndex = (int)j.Conflict;
        _propagate.Checked = j.PropagateDeletes;
        _exclude.Text = string.Join(Environment.NewLine, j.Exclude);
        _include.Text = string.Join(Environment.NewLine, j.Include);
        _minKB.Value = j.MinSizeKB; _maxKB.Value = j.MaxSizeKB; _olderDays.Value = j.SkipOlderThanDays;
        (j.UseRecycleBin ? _verRecycle : j.Versioning ? _verHistory : _verNone).Checked = true; _keepDays.Value = j.KeepVersionsDays;
        _createMissing.Checked = j.CreateMissingFolders; _moveMode.Checked = j.MoveMode;
        _exEmpty.Checked = j.ExcludeEmptyFolders; _exHidden.Checked = j.ExcludeHidden; _exSystem.Checked = j.ExcludeSystem; _exTemp.Checked = j.ExcludeTemporary;
        (j.Links switch { LinkMode.Skip => _linkSkip, LinkMode.Follow => _linkFollow, _ => _linkFiles }).Checked = true;
        _freeSpace.Checked = j.CheckFreeSpace; _ctime.Checked = j.CopyCreationTime; _attrs.Checked = j.CopyAttributes; _safeCopy.Checked = j.SafeCopy;
        _skipChanged.Checked = j.SkipChangedSinceAnalyze; _waitSec.Value = Math.Clamp(j.WaitBeforeSyncSec, 0, 3600);
        _retrySec.Value = Math.Clamp(j.RetrySeconds, 0, 3600); _lockMin.Value = Math.Clamp(j.WaitForLocksMinutes, 0, 1440);
        _analyzeCmd.Text = j.Auto.AnalyzeCommand; _clearList.Checked = j.Auto.ClearListAfterRun; _safety.Value = j.SafetyDeletePercent; _verify.Checked = j.VerifyHash;
        _threads.Value = Math.Clamp(j.Threads, 1, 32); _bandwidth.Value = j.BandwidthKBps; _moves.Checked = j.DetectMoves; _timeShift.Checked = j.TimeShiftTolerance;

        var a = j.Auto;
        _onChange.Checked = a.OnFileChange; _changeDelay.Value = Math.Clamp(a.FileChangeDelaySec, 1, 3600); _changeAct.SelectedIndex = (int)a.FileChangeAction;
        _onConnect.Checked = a.OnFolderConnect; _connectAct.SelectedIndex = (int)a.FolderConnectAction;
        _onStart.Checked = a.OnStart; _startDelay.Value = Math.Clamp(a.StartDelaySec, 0, 3600); _startAct.SelectedIndex = (int)a.StartAction;
        _periodic.Checked = a.Periodic; _hours.Value = Math.Clamp(a.PeriodHours, 0, 8760); _minutes.Value = Math.Clamp(a.PeriodMinutes, 0, 59); _periodAct.SelectedIndex = (int)a.PeriodicAction;
        _onSchedule.Checked = a.OnSchedule; _schedule = Clone(a.Schedule ?? new CronSchedule()); _schedAct.SelectedIndex = (int)a.ScheduleAction; _catchUp.Checked = a.CatchUpMissed;
        _onLogoff.Checked = a.OnLogoff;
        _afterJob.Checked = !string.IsNullOrEmpty(a.AfterJobId); _afterOk.Checked = a.AfterJobOnlyIfOk; _afterAct.SelectedIndex = (int)a.AfterJobAction;
        _afterWhich.SelectedItem = _afterWhich.Items.Cast<JobItem>().FirstOrDefault(x => x.Job.Id == a.AfterJobId);
        if (_afterWhich.SelectedIndex < 0 && _afterWhich.Items.Count > 0) _afterWhich.SelectedIndex = 0;
        _acOnly.Checked = a.OnlyOnAcPower;
        _window.Checked = a.UseTimeWindow; _winStart.Text = a.WindowStart; _winEnd.Text = a.WindowEnd;
        _limitChanges.Checked = a.MaxChangedPercent > 0; _changePct.Value = a.MaxChangedPercent > 0 ? a.MaxChangedPercent : 50;
        _retry.Checked = a.RetryCount > 0; _retryCount.Value = Math.Max(1, a.RetryCount > 0 ? a.RetryCount : 3); _retryMin.Value = Math.Clamp(a.RetryMinutes, 1, 1440);
        _maxRun.Checked = a.MaxRunMinutes > 0; _maxRunMin.Value = a.MaxRunMinutes > 0 ? a.MaxRunMinutes : 120;
        _pre.Text = a.PreCommand; _post.Text = a.PostCommand; _postErrors.Checked = a.PostOnlyOnErrors;
        _notify.SelectedIndex = (int)a.Notify; _power.SelectedIndex = (int)a.AfterRun; _powerOk.Checked = a.AfterRunOnlyIfOk; _powerAuto.Checked = a.AfterRunAutoOnly;

        foreach (var c in new Control[] { _onChange, _onConnect, _onStart, _periodic, _onSchedule, _onLogoff, _afterJob, _window, _limitChanges, _retry, _maxRun, _power })
            if (c is CheckBox cb) cb.CheckedChanged += (_, _) => UpdateUi(); else if (c is ComboBox co) co.SelectedIndexChanged += (_, _) => UpdateUi();
        UpdateUi();
    }

    static CronSchedule Clone(CronSchedule s) => new() { Minute = s.Minute, Hour = s.Hour, DayOfWeek = s.DayOfWeek, DayOfMonth = s.DayOfMonth, Month = s.Month };

    bool Save()
    {
        if (string.IsNullOrWhiteSpace(_name.Text)) return Fail("Give the job a name.", 0);
        if (string.IsNullOrWhiteSpace(_left.Text) || string.IsNullOrWhiteSpace(_right.Text)) return Fail("Choose both a left and a right folder.", 0);
        if (string.Equals(_left.Text.Trim().TrimEnd('\\'), _right.Text.Trim().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return Fail("Left and right must be different folders.", 0);
        if (_periodic.Checked && _hours.Value == 0 && _minutes.Value == 0) return Fail("Set how often to run: at least 1 minute.", 2);
        if (_onSchedule.Checked && _schedule.Validate() is { } err) return Fail("Schedule: " + err, 2);
        if (_window.Checked && (!TimeSpan.TryParse(_winStart.Text, out _) || !TimeSpan.TryParse(_winEnd.Text, out _))) return Fail("Enter the time window as 24-hour times, like 22:00 and 06:00.", 2);
        if (_afterJob.Checked && _afterWhich.SelectedItem == null) return Fail("Choose which job this one should run after.", 2);

        var j = Job;
        j.Name = _name.Text.Trim(); j.LeftPath = _left.Text.Trim(); j.RightPath = _right.Text.Trim();
        j.Mode = _twoWay.Checked ? SyncMode.TwoWay : _backup.Checked ? SyncMode.Backup : SyncMode.Mirror;
        j.Conflict = (ConflictPolicy)_conflict.SelectedIndex; j.PropagateDeletes = _propagate.Checked;
        j.Exclude = Lines(_exclude); j.Include = Lines(_include);
        j.MinSizeKB = (long)_minKB.Value; j.MaxSizeKB = (long)_maxKB.Value; j.SkipOlderThanDays = (int)_olderDays.Value;
        j.Versioning = !_verNone.Checked; j.UseRecycleBin = _verRecycle.Checked;
        j.CreateMissingFolders = _createMissing.Checked; j.MoveMode = _moveMode.Checked && _backup.Checked;
        j.ExcludeEmptyFolders = _exEmpty.Checked; j.ExcludeHidden = _exHidden.Checked; j.ExcludeSystem = _exSystem.Checked; j.ExcludeTemporary = _exTemp.Checked;
        j.Links = _linkSkip.Checked ? LinkMode.Skip : _linkFollow.Checked ? LinkMode.Follow : LinkMode.FilesOnly;
        j.CheckFreeSpace = _freeSpace.Checked; j.CopyCreationTime = _ctime.Checked; j.CopyAttributes = _attrs.Checked; j.SafeCopy = _safeCopy.Checked;
        j.SkipChangedSinceAnalyze = _skipChanged.Checked; j.WaitBeforeSyncSec = (int)_waitSec.Value;
        j.RetrySeconds = (int)_retrySec.Value; j.WaitForLocksMinutes = (int)_lockMin.Value;
        j.KeepVersionsDays = (int)_keepDays.Value; j.SafetyDeletePercent = (int)_safety.Value; j.VerifyHash = _verify.Checked;
        j.Threads = (int)_threads.Value; j.BandwidthKBps = (int)_bandwidth.Value; j.DetectMoves = _moves.Checked; j.TimeShiftTolerance = _timeShift.Checked;

        var a = j.Auto ??= new AutoOptions();
        a.OnFileChange = _onChange.Checked; a.FileChangeDelaySec = (int)_changeDelay.Value; a.FileChangeAction = (AutoAction)_changeAct.SelectedIndex;
        a.OnFolderConnect = _onConnect.Checked; a.FolderConnectAction = (AutoAction)_connectAct.SelectedIndex;
        a.OnStart = _onStart.Checked; a.StartDelaySec = (int)_startDelay.Value; a.StartAction = (AutoAction)_startAct.SelectedIndex;
        a.Periodic = _periodic.Checked; a.PeriodHours = (int)_hours.Value; a.PeriodMinutes = (int)_minutes.Value; a.PeriodicAction = (AutoAction)_periodAct.SelectedIndex;
        a.OnSchedule = _onSchedule.Checked; a.Schedule = _schedule; a.ScheduleAction = (AutoAction)_schedAct.SelectedIndex; a.CatchUpMissed = _catchUp.Checked;
        a.OnLogoff = _onLogoff.Checked;
        a.AfterJobId = _afterJob.Checked ? ((JobItem)_afterWhich.SelectedItem).Job.Id : null; a.AfterJobOnlyIfOk = _afterOk.Checked; a.AfterJobAction = (AutoAction)_afterAct.SelectedIndex;
        a.OnlyOnAcPower = _acOnly.Checked;
        a.UseTimeWindow = _window.Checked; a.WindowStart = Norm(_winStart.Text, a.WindowStart); a.WindowEnd = Norm(_winEnd.Text, a.WindowEnd);
        a.MaxChangedPercent = _limitChanges.Checked ? (int)_changePct.Value : 0;
        a.RetryCount = _retry.Checked ? (int)_retryCount.Value : 0; a.RetryMinutes = (int)_retryMin.Value;
        a.MaxRunMinutes = _maxRun.Checked ? (int)_maxRunMin.Value : 0;
        a.PreCommand = _pre.Text.Trim(); a.PostCommand = _post.Text.Trim(); a.PostOnlyOnErrors = _postErrors.Checked;
        a.AnalyzeCommand = _analyzeCmd.Text.Trim(); a.ClearListAfterRun = _clearList.Checked;
        a.Notify = (NotifyMode)_notify.SelectedIndex; a.AfterRun = (PowerAction)_power.SelectedIndex; a.AfterRunOnlyIfOk = _powerOk.Checked; a.AfterRunAutoOnly = _powerAuto.Checked;
        return true;
    }

    static string Norm(string s, string fallback) => TimeSpan.TryParse(s, out var t) ? $"{(int)t.TotalHours % 24:00}:{t.Minutes:00}" : fallback;

    bool Fail(string msg, int page) { _nav.SelectedIndex = page; MessageBox.Show(this, msg, "Synqra", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
    static List<string> Lines(TextBox t) => t.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    sealed record JobItem(SyncJob Job) { public override string ToString() => Job.Name; }

    // ───────── layout helpers ─────────

    static TextBox Multi() => new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 110, AcceptsReturn = true, Font = new Font("Consolas", 9.5f) };
    static CheckBox Check(string text) => new() { Text = text, AutoSize = true };
    static NumericUpDown Num(decimal min, decimal max, int width = 110) => new() { Minimum = min, Maximum = max, Width = width, ThousandsSeparator = true };
    static ComboBox Combo(int w) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = w };
    static ComboBox ActCombo() { var c = Combo(110); c.Items.AddRange(new object[] { "Sync", "Analyze only" }); return c; }
    static TextBox TimeBox() => new() { Width = 60, TextAlign = HorizontalAlignment.Center };
    static Label Unit(string s) => new() { Text = s, AutoSize = true, Margin = new Padding(2, 7, 6, 3) };
    static Label Hint(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8) };

    static FlowLayoutPanel Flow(params Control[] cs)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), FlowDirection = FlowDirection.LeftToRight };
        foreach (var c in cs) { if (c is not Label) c.Margin = new Padding(3, 3, 3, 3); f.Controls.Add(c); }
        return f;
    }

    static Control Indent(Control c) { c.Margin = new Padding(34, 0, 3, 6); return c; }

    PictureBox InfoIcon(string tip)
    {
        int s = (int)(16 * DeviceDpi / 96f);
        var pb = new PictureBox { Image = Icons.Plain("info", Icons.Sky, s), Size = new Size(s, s), Margin = new Padding(4, 8, 3, 3), Cursor = Cursors.Help };
        _tips.SetToolTip(pb, tip);
        return pb;
    }

    PictureBox RowIcon(string glyph, Color c)
    {
        int s = (int)(20 * DeviceDpi / 96f);
        return new PictureBox { Image = Icons.Plain(glyph, c, s), Size = new Size(s, s), Margin = new Padding(0, 5, 6, 3) };
    }

    void Section(TableLayoutPanel g, string title, string sub)
    {
        var l = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(0, g.RowCount == 0 ? 2 : 18, 3, 0) };
        AddFull(g, l, 4);
        AddFull(g, Hint(sub), 4);
    }

    void AddFull(TableLayoutPanel g, Control c, int span = 4)
    {
        int r = g.RowCount++;
        g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        g.Controls.Add(c, 0, r);
        g.SetColumnSpan(c, span);
    }

    void Trigger(TableLayoutPanel g, string glyph, Color color, CheckBox box, Control settings, ComboBox action, string tip)
    {
        int r = g.RowCount++;
        g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        box.Margin = new Padding(0, 6, 0, 3);
        g.Controls.Add(Flow(RowIcon(glyph, color), box, InfoIcon(tip)), 0, r);
        if (settings != null) { settings.Margin = new Padding(12, 0, 3, 0); g.Controls.Add(settings, 1, r); }
        if (action != null)
        {
            g.Controls.Add(new Label { Text = "Do", AutoSize = true, Margin = new Padding(8, 7, 3, 3), ForeColor = SystemColors.GrayText }, 2, r);
            action.Margin = new Padding(3, 3, 0, 3);
            g.Controls.Add(action, 3, r);
        }
        else if (box == _onLogoff) g.Controls.Add(new Label { Text = "Sync", AutoSize = true, Margin = new Padding(6, 7, 3, 3), ForeColor = SystemColors.GrayText }, 3, r);
    }

    void Cond(TableLayoutPanel g, string glyph, CheckBox box, Control settings, string tip) => Trigger(g, glyph, Icons.Slate, box, settings, null, tip);

    static TableLayoutPanel Table()
    {
        var t = new TableLayoutPanel { ColumnCount = 2, AutoScroll = true, Padding = new Padding(0, 0, 10, 10) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    static void Row(TableLayoutPanel t, string label, Control c)
    {
        int r = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(3, 7, 3, 3) }, 0, r);
        if (c is TextBox or Panel) c.Dock = DockStyle.Fill;
        c.Margin = new Padding(3, 4, 3, 4);
        t.Controls.Add(c, 1, r);
    }

    Panel PathPicker(TextBox box)
    {
        var p = new Panel { Height = 28 };
        var b = new Button { Text = "Browse…", Dock = DockStyle.Right, Width = 85 };
        var c = new Button { Text = "Cloud…", Dock = DockStyle.Right, Width = 75 };
        c.Click += (_, _) =>
        {
            if (!Rclone.IsAvailable) { MessageBox.Show(this, "Cloud folders need rclone.exe next to Synqra.exe (free from rclone.org).", "Synqra"); return; }
            using var f = new CloudFolderPicker(box.Text);
            if (f.ShowDialog(this) == DialogResult.OK) box.Text = f.Result;
        };
        box.Dock = DockStyle.Fill;
        b.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Choose a folder", ShowNewFolderButton = true };
            var cur = PathResolver.Resolve(box.Text);
            if (cur != null && Directory.Exists(cur)) d.InitialDirectory = cur;
            if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
        };
        p.Controls.Add(box); p.Controls.Add(c); p.Controls.Add(b);
        return p;
    }

    Panel FilePicker(TextBox box)
    {
        var p = new Panel { Height = 28 };
        var b = new Button { Text = "Browse…", Dock = DockStyle.Right, Width = 85 };
        box.Dock = DockStyle.Fill;
        b.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "Programs and scripts|*.exe;*.cmd;*.bat;*.ps1;*.vbs|All files|*.*" };
            if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName.Contains(' ') ? $"\"{d.FileName}\"" : d.FileName;
        };
        p.Controls.Add(box); p.Controls.Add(b);
        return p;
    }
}

/// <summary>The schedule dialog: quick setup (time + days), five cron-style fields, and a preview of the next runs.</summary>
sealed class ScheduleForm : Form
{
    public CronSchedule Result { get; private set; }
    readonly TextBox _min = new() { Width = 160 }, _hour = new() { Width = 160 }, _dow = new() { Width = 160 }, _dom = new() { Width = 160 }, _month = new() { Width = 160 };
    readonly TextBox _time = new() { Width = 70, Text = "03:00", TextAlign = HorizontalAlignment.Center };
    readonly CheckBox[] _days = "Sun Mon Tue Wed Thu Fri Sat".Split(' ').Select(d => new CheckBox { Text = d, AutoSize = true, Checked = true }).ToArray();
    readonly Label _summary = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 10f), Margin = new Padding(3, 8, 3, 3) };
    readonly ListBox _next = new() { Height = 110, Width = 300, IntegralHeight = false };

    public ScheduleForm(CronSchedule s, string jobName)
    {
        Text = $"Schedule for {jobName}";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        ClientSize = new Size(640, 600);
        Icon = AppIcon.Get();

        _min.Text = s.Minute; _hour.Text = s.Hour; _dow.Text = s.DayOfWeek; _dom.Text = s.DayOfMonth; _month.Text = s.Month;
        if (int.TryParse(s.Hour, out var h) && int.TryParse(s.Minute, out var m)) _time.Text = $"{h:00}:{m:00}";
        if (CronSchedule.TryParse(s.DayOfWeek, 0, 6, out var set) && set != null) for (int i = 0; i < 7; i++) _days[i].Checked = set.Contains(i);

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(16, 12, 16, 8), AutoScroll = true };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        void Full(Control c) { int r = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.Controls.Add(c, 0, r); t.SetColumnSpan(c, 3); }
        void Row(string label, Control c, string range)
        {
            int r = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, 0, r);
            t.Controls.Add(c, 1, r);
            t.Controls.Add(new Label { Text = range, AutoSize = true, Margin = new Padding(6, 7, 3, 3), ForeColor = SystemColors.GrayText }, 2, r);
            c.TextChanged += (_, _) => Preview();
        }
        Label Head(string s2) => new() { Text = s2, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(0, 6, 3, 4) };

        Full(Head("Quick setup"));
        var days = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        days.Controls.Add(new Label { Text = "At", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        days.Controls.Add(_time);
        days.Controls.Add(new Label { Text = "on", AutoSize = true, Margin = new Padding(8, 7, 3, 3) });
        foreach (var d in _days) days.Controls.Add(d);
        var apply = new Button { Text = "Use these", AutoSize = true };
        apply.Click += (_, _) => ApplyQuick();
        days.Controls.Add(apply);
        Full(days);
        var presets = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 6) };
        void Preset(string text, string mi, string hr, string dw, string dm)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (_, _) => { _min.Text = mi; _hour.Text = hr; _dow.Text = dw; _dom.Text = dm; _month.Text = ""; };
            presets.Controls.Add(b);
        }
        Preset("Every 15 minutes", "*/15", "", "", "");
        Preset("Every hour", "0", "", "", "");
        Preset("Every 4 hours", "0", "*/4", "", "");
        Preset("Weekdays 9–5, hourly", "0", "9-17", "1-5", "");
        Preset("1st of each month", "0", "3", "", "1");
        Full(presets);

        Full(Head("It runs whenever the time matches all of these"));
        Row("Minute", _min, "0 to 59");
        Row("Hour", _hour, "0 to 23");
        Row("Day of week", _dow, "0 = Sun … 6 = Sat");
        Row("Day of month", _dom, "1 to 31");
        Row("Month", _month, "1 to 12");
        Full(new Label
        {
            AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(590, 0), Margin = new Padding(3, 4, 3, 4),
            Text = "Empty matches any value.  5 one value.  1,3,5 a list.  9-17 a range.  0-23/2 a range with a step.  */15 every 15.\n" +
                   "Example: Minute 15, Hour 3, Day of week 1,3,5, Month 3-10/3 runs at 03:15 on Mon, Wed and Fri in March, June and September."
        });
        Full(_summary);
        Full(new Label { Text = "Next runs:", AutoSize = true, Margin = new Padding(3, 2, 3, 2) });
        Full(_next);

        var ok = new Button { Text = "Save", Width = 90, Height = 30 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        ok.Click += (_, _) =>
        {
            var c = Current();
            if (c.Validate() is { } err) { MessageBox.Show(this, err, "Schedule", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            Result = c; DialogResult = DialogResult.OK;
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(10) };
        bar.Controls.Add(cancel); bar.Controls.Add(ok);
        AcceptButton = ok; CancelButton = cancel;
        Controls.Add(t); Controls.Add(bar);
        Theme.Attach(this);
        Preview();
    }

    CronSchedule Current() => new() { Minute = _min.Text.Trim(), Hour = _hour.Text.Trim(), DayOfWeek = _dow.Text.Trim(), DayOfMonth = _dom.Text.Trim(), Month = _month.Text.Trim() };

    void ApplyQuick()
    {
        if (!TimeSpan.TryParse(_time.Text, out var t) || t.TotalHours >= 24) { MessageBox.Show(this, "Enter a 24-hour time like 03:00 or 18:30.", "Schedule"); return; }
        var on = Enumerable.Range(0, 7).Where(i => _days[i].Checked).ToList();
        if (on.Count == 0) { MessageBox.Show(this, "Tick at least one day.", "Schedule"); return; }
        _min.Text = t.Minutes.ToString(); _hour.Text = t.Hours.ToString();
        _dow.Text = on.Count == 7 ? "" : string.Join(",", on);
        _dom.Text = ""; _month.Text = "";
    }

    void Preview()
    {
        var c = Current();
        _next.Items.Clear();
        var err = c.Validate();
        if (err != null) { _summary.Text = "⚠ " + err; _summary.ForeColor = Theme.Current.Warn; return; }
        _summary.Text = "Runs: " + c.Describe();
        _summary.ForeColor = Theme.Current.Text;
        var t = DateTime.Now;
        for (int i = 0; i < 6 && c.Next(t) is { } n; i++) { _next.Items.Add(n.ToString("dddd, MMM d yyyy  HH:mm")); t = n; }
    }
}
