using Synqra.Core;

namespace Synqra.App;

sealed class JobEditorForm : Form
{
    public SyncJob Job { get; }

    readonly TextBox _name = new(), _left = new(), _right = new(), _include = Multi(), _exclude = Multi();
    readonly RadioButton _twoWay = new() { Text = "Two-way sync", AutoSize = true },
                         _backup = new() { Text = "Backup  (Left → Right, never deletes)", AutoSize = true },
                         _mirror = new() { Text = "Mirror  (Left → Right, exact copy)", AutoSize = true };
    readonly Label _modeHelp = new() { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = SystemColors.GrayText };
    readonly ComboBox _conflict = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly CheckBox _propagate = Check("Sync deletions (a file deleted on one side is deleted on the other)"),
                      _versioning = Check("Keep old and deleted versions (in a hidden .synqra\\history folder)"),
                      _verify = Check("Verify every copy with a SHA-256 checksum (slower, safest)"),
                      _moves = Check("Detect renamed / moved files (move instead of re-copying)"),
                      _timeShift = Check("Ignore whole-hour time shifts (daylight saving, FAT drives)"),
                      _realTime = Check("Real-time: sync a few seconds after files change"),
                      _onDrive = Check("When the drive/folder becomes available (USB plugged in, network connected)");
    readonly NumericUpDown _keepDays = Num(0, 3650), _safety = Num(0, 100), _threads = Num(1, 32), _bandwidth = Num(0, 10_000_000),
                           _interval = Num(0, 100_000), _minKB = Num(0, long.MaxValue / 2048), _maxKB = Num(0, long.MaxValue / 2048), _olderDays = Num(0, 36500);

    public JobEditorForm(SyncJob job, bool isNew)
    {
        Job = job;
        Text = isNew ? "New Job" : $"Edit Job: {job.Name}";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(720, 620);
        MinimumSize = new Size(640, 560);
        ShowInTaskbar = false;
        MinimizeBox = false;
        Icon = AppIcon.Get();

        _conflict.Items.AddRange(new object[] { "Newer file wins (loser kept in history)", "Keep both (rename one copy)", "Left always wins", "Right always wins", "Ask me (skip until I choose)" });

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 5) };
        tabs.TabPages.Add(General());
        tabs.TabPages.Add(Filters());
        tabs.TabPages.Add(Safety());
        tabs.TabPages.Add(Automation());
        tabs.TabPages.Add(Advanced());

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Width = 90, Height = 30 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 48, Padding = new Padding(8) };
        bar.Controls.Add(cancel); bar.Controls.Add(ok);
        AcceptButton = ok; CancelButton = cancel;
        Controls.Add(tabs); Controls.Add(bar);
        ok.Click += (_, e) => { if (!Save()) DialogResult = DialogResult.None; };

        LoadJob(job);
        Theme.Attach(this);
    }

    // ───────── tabs ─────────

    TabPage General()
    {
        var t = Table();
        Row(t, "Job name", _name);
        Row(t, "Left folder", PathPicker(_left));
        Row(t, "Right folder", PathPicker(_right));
        var tip = Hint("Either side can be a cloud folder (OneDrive, Google Drive, Dropbox, Nextcloud…): click Cloud…, or type account:Folder. " +
                       "For a USB drive whose letter changes, write [DriveName]\\Folder, e.g. [BACKUP]\\Documents. Network paths like \\\\server\\share work too.");
        Row(t, "", tip);
        var modes = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        modes.Controls.AddRange(new Control[] { _twoWay, _backup, _mirror, _modeHelp });
        foreach (var rb in new[] { _twoWay, _backup, _mirror }) rb.CheckedChanged += (_, _) => UpdateModeUi();
        Row(t, "Mode", modes);
        Row(t, "Conflicts", _conflict);
        Row(t, "", _propagate);
        return Page("General", t);
    }

    TabPage Filters()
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
        return Page("Filters", t);
    }

    TabPage Safety()
    {
        var t = Table();
        Row(t, "", _versioning);
        Row(t, "Keep versions for (days)", _keepDays);
        Row(t, "", Hint("0 = keep forever. Open Job → History / Restore to bring files back."));
        Row(t, "Safety stop at (% deleted)", _safety);
        Row(t, "", Hint("If a sync would delete more than this share of a side's files (and at least 10), Synqra asks first, and automatic runs stop. This protects you when a drive is unplugged or a folder is emptied by mistake. 0 = off."));
        Row(t, "", _verify);
        return Page("Versions && Safety", t);
    }

    TabPage Automation()
    {
        var t = Table();
        Row(t, "Run every (minutes)", _interval);
        Row(t, "", Hint("0 = off. Automatic runs happen while Synqra is open or in the system tray. Turn on Tools → Start with Windows to keep them going."));
        Row(t, "", _realTime);
        Row(t, "", Hint("Real-time watches local folders only. For changes made in the cloud, also set a schedule (e.g. every 15 minutes)."));
        Row(t, "", _onDrive);
        Row(t, "", Hint("Prefer Windows Task Scheduler? Run:  Synqra.exe --run \"Job name\""));
        return Page("Automation", t);
    }

    TabPage Advanced()
    {
        var t = Table();
        Row(t, "Parallel copies", _threads);
        Row(t, "Bandwidth limit (KB/s)", _bandwidth);
        Row(t, "", Hint("0 = unlimited. Useful for syncing over slow networks or VPNs without hogging them."));
        Row(t, "", _moves);
        Row(t, "", _timeShift);
        var reset = new Button { Text = "Forget sync history (next run acts like a first sync)", AutoSize = true };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Synqra will forget what both sides looked like last time. The next run will merge both folders and won't delete anything. Continue?", "Reset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Storage.DeleteState(Job.Id);
        };
        Row(t, "", reset);
        return Page("Advanced", t);
    }

    void UpdateModeUi()
    {
        bool two = _twoWay.Checked;
        _conflict.Enabled = two; _propagate.Enabled = two;
        _modeHelp.Text = two ? "New, changed and deleted files flow both ways. Best for keeping two working copies the same (laptop ⇄ desktop, PC ⇄ NAS)."
            : _backup.Checked ? "New and changed files are copied from left to right. Nothing on the right is ever deleted. Overwritten files are kept as versions."
            : "The right becomes an exact copy of the left. Files only on the right are removed (kept in history if versioning is on).";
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
        _versioning.Checked = j.Versioning; _keepDays.Value = j.KeepVersionsDays; _safety.Value = j.SafetyDeletePercent; _verify.Checked = j.VerifyHash;
        _interval.Value = j.IntervalMinutes; _realTime.Checked = j.RealTime; _onDrive.Checked = j.OnDriveConnect;
        _threads.Value = Math.Clamp(j.Threads, 1, 32); _bandwidth.Value = j.BandwidthKBps; _moves.Checked = j.DetectMoves; _timeShift.Checked = j.TimeShiftTolerance;
        UpdateModeUi();
    }

    bool Save()
    {
        if (string.IsNullOrWhiteSpace(_name.Text)) return Fail("Give the job a name.");
        if (string.IsNullOrWhiteSpace(_left.Text) || string.IsNullOrWhiteSpace(_right.Text)) return Fail("Choose both a left and a right folder.");
        if (string.Equals(_left.Text.Trim().TrimEnd('\\'), _right.Text.Trim().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return Fail("Left and right must be different folders.");
        var j = Job;
        j.Name = _name.Text.Trim(); j.LeftPath = _left.Text.Trim(); j.RightPath = _right.Text.Trim();
        j.Mode = _twoWay.Checked ? SyncMode.TwoWay : _backup.Checked ? SyncMode.Backup : SyncMode.Mirror;
        j.Conflict = (ConflictPolicy)_conflict.SelectedIndex; j.PropagateDeletes = _propagate.Checked;
        j.Exclude = Lines(_exclude); j.Include = Lines(_include);
        j.MinSizeKB = (long)_minKB.Value; j.MaxSizeKB = (long)_maxKB.Value; j.SkipOlderThanDays = (int)_olderDays.Value;
        j.Versioning = _versioning.Checked; j.KeepVersionsDays = (int)_keepDays.Value; j.SafetyDeletePercent = (int)_safety.Value; j.VerifyHash = _verify.Checked;
        j.IntervalMinutes = (int)_interval.Value; j.RealTime = _realTime.Checked; j.OnDriveConnect = _onDrive.Checked;
        j.Threads = (int)_threads.Value; j.BandwidthKBps = (int)_bandwidth.Value; j.DetectMoves = _moves.Checked; j.TimeShiftTolerance = _timeShift.Checked;
        return true;
    }

    bool Fail(string msg) { MessageBox.Show(this, msg, "Synqra", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
    static List<string> Lines(TextBox t) => t.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    // ───────── layout helpers ─────────

    static TextBox Multi() => new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 110, AcceptsReturn = true, Font = new Font("Consolas", 9.5f) };
    static CheckBox Check(string text) => new() { Text = text, AutoSize = true };
    static NumericUpDown Num(decimal min, decimal max) => new() { Minimum = min, Maximum = max, Width = 110, ThousandsSeparator = true };
    static Label Hint(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8) };

    static TableLayoutPanel Table()
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(10) };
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

    static TabPage Page(string title, Control content) { var p = new TabPage(title) { UseVisualStyleBackColor = true }; p.Controls.Add(content); return p; }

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
}
