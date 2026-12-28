using System.Diagnostics;
using Synqra.Core;

namespace Synqra.App;

/// <summary>Help → About: product info plus the complete user guide, one topic per page.</summary>
sealed class AboutForm : Form
{
    public const string Publisher = "ClickOnPC.com";
    public const string PublisherUrl = "https://clickonpc.com";

    readonly ListBox _topics = new() { Dock = DockStyle.Left, Width = 210, IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 30 };
    readonly RichTextBox _body = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = true, WordWrap = true };
    readonly Panel _header = new() { Dock = DockStyle.Top, Height = 84 };
    readonly Label _title = new() { Text = "Synqra", AutoSize = true, Font = new Font("Segoe UI", 18f, FontStyle.Bold), Location = new Point(84, 10) };
    readonly Label _sub = new() { AutoSize = true, UseMnemonic = false, Location = new Point(86, 50) };
    readonly LinkLabel _by = new() { Text = "by " + Publisher, AutoSize = true, Font = new Font("Segoe UI", 10f), Location = new Point(200, 22) };
    readonly PictureBox _logo = new() { Size = new Size(56, 56), Location = new Point(16, 14), SizeMode = PictureBoxSizeMode.Zoom };

    public AboutForm(string startTopic = null)
    {
        Text = "About Synqra";
        Icon = AppIcon.Get();
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(940, 680);
        MinimumSize = new Size(700, 460);
        ShowInTaskbar = false;

        var ver = typeof(AboutForm).Assembly.GetName().Version;
        _sub.Text = $"Version {ver?.Major}.{ver?.Minor} · Free file sync & backup for Windows · No subscriptions, no accounts, no telemetry";
        _logo.Image = Icon?.ToBitmap();
        _by.LinkClicked += (_, _) => OpenUrl(PublisherUrl);
        _title.SizeChanged += (_, _) => _by.Left = _title.Right + 6;
        _header.Controls.AddRange(new Control[] { _logo, _title, _by, _sub });

        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
        var site = new Button { Text = "Visit " + Publisher, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
        site.Click += (_, _) => OpenUrl(PublisherUrl);
        var data = new Button { Text = "Open data folder", AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
        data.Click += (_, _) => { Directory.CreateDirectory(Storage.DataDir); Process.Start("explorer.exe", Storage.DataDir); };
        var copyright = new Label { Text = $"© {DateTime.Now.Year} {Publisher}. Cloud access by rclone (MIT license).", AutoSize = true, Tag = "muted", ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 50 };
        bottom.Controls.AddRange(new Control[] { site, data, copyright, close });
        bottom.Layout += (_, _) =>
        {
            site.Location = new Point(12, (bottom.Height - site.Height) / 2);
            data.Location = new Point(site.Right + 8, site.Top);
            copyright.Location = new Point(data.Right + 14, (bottom.Height - copyright.Height) / 2);
            close.Location = new Point(bottom.Width - close.Width - 12, site.Top);
        };
        AcceptButton = close; CancelButton = close;

        var split = new Panel { Dock = DockStyle.Left, Width = 1, Tag = "divider" };
        var bodyHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 8, 8) };
        bodyHost.Controls.Add(_body);
        Controls.Add(bodyHost);
        Controls.Add(split);
        Controls.Add(_topics);
        Controls.Add(bottom);
        Controls.Add(_header);

        foreach (var t in Topics) _topics.Items.Add(t.Title);
        _topics.DrawItem += DrawTopic;
        _topics.SelectedIndexChanged += (_, _) => Render();
        _body.LinkClicked += (_, e) => OpenUrl(e.LinkText);

        Theme.Attach(this);
        ApplyColors();
        Theme.Changed += OnTheme;
        FormClosed += (_, _) => Theme.Changed -= OnTheme;

        int start = startTopic == null ? 0 : Math.Max(0, Array.FindIndex(Topics, t => t.Title == startTopic));
        _topics.SelectedIndex = start;
    }

    void OnTheme() { Theme.Apply(this); ApplyColors(); Render(); }

    void ApplyColors()
    {
        var p = Theme.Current;
        _header.BackColor = p.Header;
        _topics.BackColor = p.Header; _topics.ForeColor = p.Text;
        _body.BackColor = p.Window; _body.Parent.BackColor = p.Window;
        foreach (Control c in Controls) if (c.Tag as string == "divider") c.BackColor = p.Border;
        _sub.ForeColor = p.Muted;
        _topics.Invalidate();
    }

    void DrawTopic(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var p = Theme.Current;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(sel ? p.Selection : p.Header)) e.Graphics.FillRectangle(b, e.Bounds);
        var r = e.Bounds; r.X += 14; r.Width -= 14;
        TextRenderer.DrawText(e.Graphics, _topics.Items[e.Index].ToString(), _topics.Font, r, sel ? p.SelectionText : p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>Lines starting with "# " are headings, "- " bullets, "> " tips; everything else is a paragraph.</summary>
    void Render()
    {
        if (_topics.SelectedIndex < 0) return;
        var topic = Topics[_topics.SelectedIndex];
        var p = Theme.Current;
        var baseFont = new Font("Segoe UI", 10.5f);
        _body.SuspendLayout();
        _body.Clear();
        _body.BackColor = p.Window;
        void Add(string text, Font f, Color c, int indent = 0, int hanging = 0, int after = 6)
        {
            _body.SelectionStart = _body.TextLength;
            _body.SelectionFont = f; _body.SelectionColor = c;
            _body.SelectionIndent = indent; _body.SelectionHangingIndent = hanging;
            _body.SelectionBullet = false;
            _body.AppendText(text + "\n");
            if (after > 0)
            {
                _body.SelectionStart = _body.TextLength;
                _body.SelectionFont = new Font("Segoe UI", after);
                _body.AppendText("\n");
            }
        }
        Add(topic.Title, new Font("Segoe UI", 16f, FontStyle.Bold), p.Text, after: 4);
        foreach (var raw in topic.Lines)
        {
            if (raw.StartsWith("# ")) Add(raw[2..], new Font("Segoe UI", 12f, FontStyle.Bold), p.Accent, after: 2);
            else if (raw.StartsWith("- ")) Add("•  " + raw[2..], baseFont, p.Text, indent: 8, hanging: 16, after: 2);
            else if (raw.StartsWith("> ")) Add("Tip: " + raw[2..], new Font("Segoe UI", 10.5f, FontStyle.Italic), p.Muted, indent: 8, after: 6);
            else if (raw.Length == 0) Add("", baseFont, p.Text, after: 0);
            else Add(raw, baseFont, p.Text);
        }
        _body.SelectionStart = 0; _body.ScrollToCaret();
        _body.ResumeLayout();
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    sealed record Topic(string Title, params string[] Lines);

    static readonly Topic[] Topics =
    {
        new("Welcome",
            "Synqra keeps folders in step and backs them up: PC to USB drive, laptop to desktop, PC to NAS or network share, or PC to cloud storage such as OneDrive, Google Drive, Dropbox and Nextcloud.",
            "It's free. There's no subscription, no sign-up and no telemetry. Your files go straight between your own folders and accounts.",
            "# What it can do",
            "- Two-way sync, one-way backup, and exact mirror copies",
            "- Preview every change before anything is copied or deleted",
            "- Keep old and deleted versions so you can restore them later",
            "- A safety stop that pauses before a sync deletes a large share of your files",
            "- Run on a schedule, in real time when files change, or when a USB drive is plugged in",
            "- Sync with 70+ cloud services through the bundled rclone",
            "- Light and dark themes",
            "Pick a topic on the left to learn more.",
            $"Synqra is brought to you by {Publisher}: {PublisherUrl}"),

        new("Getting started",
            "# 1. Create a job",
            "A job is a pair of folders plus the rules for keeping them in step. Click New Job on the toolbar (or File → New job…).",
            "- Give the job a name, such as \"Laptop ⇄ USB\".",
            "- Left folder and Right folder: click Browse… for a folder on this PC, a USB drive or a network share, or Cloud… for a cloud account.",
            "- Choose a mode (see Sync modes) and click Save.",
            "# 2. Analyze",
            "Select the job and click Analyze (F5). Synqra compares both sides and lists every planned change: copies, deletions, moves and conflicts. Nothing is changed yet.",
            "# 3. Sync",
            "Click Sync (F6) to carry out the plan. A big progress bar shows the percentage, files done, time elapsed and remaining, and the average speed. The summary bar shows the result when it finishes.",
            "> The first run of a two-way job merges both folders and never deletes anything, because Synqra doesn't yet know what each side looked like before.",
            "# The main window",
            "- Toolbar: New Job, Analyze, Sync, Stop, AutoRun (on/off for every job), Options, History and Delete. The sun/moon button switches the theme.",
            "- Left: your jobs. The icon shows the last result (green tick, red cross, amber warning, purple clock = waiting to run), and the status shows when it ran and when it runs next. Right-click a job for quick actions.",
            "- Top right: the two folders as cards, with the kind of drive (local, USB, network, cloud), free space, and how much space the sync needs. The bar turns red if there isn't enough room.",
            "- Middle: the plan from the last Analyze, or what the last sync did. Buttons above it filter the list: All, To Right, To Left, Deletes, Moves and Conflicts, with counts.",
            "- Bottom: the log of each run. Job → Open job log shows the full log file."),

        new("Sync modes",
            "# Two-way sync",
            "New, changed and deleted files flow in both directions. Use it to keep two working copies the same, such as laptop and desktop, or PC and NAS.",
            "Synqra remembers what both sides looked like after the last sync, so it can tell a file you deleted from a file that's new on the other side.",
            "# Backup (Left → Right)",
            "New and changed files are copied from left to right, and a right-side file that differs from the left is replaced by the left copy. Nothing on the right is ever deleted, even if you delete it on the left. Best for backups you never want to lose.",
            "# Mirror (Left → Right, exact copy)",
            "Makes the right side an exact copy of the left. Files deleted or changed on the right are put back to match the left, and extra files on the right are removed.",
            "> With Keep old and deleted versions turned on (the default), anything Mirror removes or overwrites is saved in history first, so you can get it back.",
            "# Sync deletions",
            "On the General page of the job's Options, \"Sync deletions\" decides whether a file deleted on one side is also deleted on the other (two-way). Turn it off to never delete anything automatically."),

        new("Analyze and review",
            "Analyze (F5) shows the full plan before anything happens. Each row is one action:",
            "- → Copy Left to Right, or ← Copy Right to Left: a new or changed file",
            "- Delete: a file removed on the other side",
            "- Move / rename: a file that was renamed or moved, moved on the other side instead of copied again",
            "- Conflict: the file changed on both sides since the last sync",
            "# Change the plan before syncing",
            "- Untick a row to skip it this time.",
            "- Select rows and right-click to choose \"→ Copy Left to Right\" or \"← Copy Right to Left\" yourself, or Skip these / Include these.",
            "- Right-click → Show left file / Show right file in Explorer to look at a file first.",
            "Then click Sync. Only the ticked rows run.",
            "> Press Esc or click Stop at any time. A copy that's interrupted never leaves a half-written file behind."),

        new("Conflicts",
            "A conflict happens when the same file was changed on both sides since the last sync. Choose what happens on the Errors / Conflicts page of the job's Options:",
            "- Newer file wins (default): the most recently changed copy is kept on both sides. The other copy is saved in history.",
            "- Keep both: both copies are kept. The right-hand copy is saved next to it with \"(conflict from right <date>)\" added to its name.",
            "- Left always wins / Right always wins: one side always takes priority.",
            "- Ask me: the file is skipped and shown as a conflict, so you can pick a direction yourself in the plan (right-click → Copy Left to Right or Copy Right to Left).",
            "> Small clock differences don't count as changes: Synqra allows 2 seconds of difference for FAT/exFAT drives and, if turned on, whole-hour shifts from daylight saving time."),

        new("Filters",
            "Use the Filters page of the job's Options to choose what's synced. Write one pattern per line.",
            "# Exclude",
            "Files and folders matching these patterns are left alone on both sides. The defaults skip Windows clutter such as Thumbs.db, desktop.ini, Office lock files (~$*), *.tmp and $RECYCLE.BIN.",
            "# Only include",
            "If you fill this in, only matching files are synced. Leave it empty to sync everything that isn't excluded.",
            "# Pattern examples",
            "- *.bak  matches any file ending in .bak, in any folder",
            "- node_modules  matches anything with that name, anywhere",
            "- cache/  a trailing slash means folders only",
            "- Photos/**/*.raw  matches .raw files anywhere under Photos (paths start at the job folder)",
            "# Size and age",
            "Min size, Max size (in KB) and \"Skip files older than (days)\" limit which files are included. 0 means no limit.",
            "# Attributes and empty folders",
            "- Exclude hidden / system / temporary files and folders: uses the Windows file attributes, on local and network folders. Temporary files are excluded by default.",
            "- Exclude empty folders: folders with no files in them, on either side, aren't created or removed.",
            "> Synqra's own .synqra folder and temporary .sftmp files are always skipped."),

        new("Versions and restore",
            "With \"Keep old and deleted versions\" on (Versions & Safety page, on by default), Synqra never throws a file away. Before it overwrites or deletes a file, the old copy is moved to a hidden .synqra\\history folder inside that synced folder, in a subfolder named with the date and time.",
            "\"Clean up history after (days)\" sets how long old versions are kept. The default is 30 days. 0 keeps them forever.",
            "Instead of history you can choose \"Send them to the Windows Recycle Bin\" (local folders only, last version only; cloud folders still use history) or \"Delete them permanently\".",
            "# Restore a file",
            "- Select the job and click History / Restore (or Job → History / Restore…).",
            "- Search by file name, and pick the version you want by date.",
            "- Restore to original place puts it back where it was. The current file, if any, is saved in history first, so nothing is lost.",
            "- Restore to… saves a copy to a folder you choose instead.",
            "- Show in Explorer opens the saved copy.",
            "History works the same way for cloud folders: it's kept in .synqra/history inside the cloud folder."),

        new("Safety stop",
            "If a sync would delete more than a set share of one side's files (50% by default, and at least 10 files), Synqra stops and asks before going ahead.",
            "This protects you when a USB drive is unplugged, a network share is offline, or a folder was emptied by mistake. Without it, a two-way sync could \"sync\" that empty folder and delete the other copy.",
            "- Interactive runs: you see a warning and can choose to continue.",
            "- Automatic runs: the job pauses and you get a notification. Open Synqra, Analyze and review the plan.",
            "- Command line: the run stops with exit code 2. Add --force to go ahead anyway.",
            "Change the limit on the Versions & Safety page. 0 turns it off.",
            "# Other built-in protections",
            "- If a folder can't be read during a scan (permissions, network glitch), nothing inside it is deleted on either side.",
            "- Safe copy (on by default): files are copied to a temporary name and renamed into place only when complete.",
            "- Free-space check (on by default): if a drive doesn't have room for what a sync needs to copy, nothing is copied and you're told why.",
            "- \"Verify every copy with a SHA-256 checksum\" double-checks each copy (slower, safest).",
            "- Automatic runs can also stop for review when more than a set share of files would change (Auto page)."),

        new("Automation",
            "Jobs run by themselves from the Auto page of the job's Options (Job → Auto options…). Turn on any mix of triggers. Each one can do a full Sync, or Analyze only (preview the changes and notify you).",
            "# Triggers",
            "- On file change (real-time): syncs a set delay after the last change (default 20 seconds), so files still being saved aren't copied half-done. If changes never stop, it syncs after 5 minutes anyway. Watches local and network folders; for cloud folders add a timer or schedule.",
            "- When folders connect: runs when both folders become available, for example when a USB drive is plugged in or a NAS comes online.",
            "- When Synqra starts: with an optional delay. Combine with Tools → Start with Windows for a \"when I sign in\" trigger.",
            "- Periodically: every so many hours and minutes, counted from the last run, so it carries on correctly after a restart.",
            "- On schedule: at set times. Click Configure… to pick a time and days, use a preset (every 15 minutes, every hour, weekdays 9 to 5…), or fill in the five fields (minute, hour, day of week, day of month, month). Each field takes a number, a list (1,15), a range (1-5), a step (*/15 or 8-18/2), or is left empty for any. The dialog lists the next run times so you can check. Missed times run when the PC wakes or Synqra starts, if you leave that ticked.",
            "- At sign-out or shutdown: Windows waits while Synqra syncs, then signs out or shuts down.",
            "- After another job finishes: chains jobs, optionally only if the first one succeeded.",
            "# Conditions",
            "- Only when plugged in (laptops on battery wait), only between two times (for example 22:00 and 06:00), don't auto-sync if more than a set percentage of files would change, retry a failed run, and stop a run that takes too long.",
            "- Runs that trigger while a condition isn't met wait in the queue and start when it is. Automatic jobs run one at a time unless you change Tools → Automatic jobs at the same time.",
            "# Keep it running",
            "- AutoRun on the toolbar (or F4) turns automatic runs on or off for every job at once.",
            "- Tools → Keep running in the tray when closed (on by default): closing the window hides Synqra to the system tray near the clock, and automatic jobs keep working. Right-click the tray icon and choose Exit to quit fully.",
            "- Tools → Start with Windows: starts Synqra in the tray when you sign in.",
            "- Tools → Show notifications for automatic syncs, or per job on the Errors / Conflicts page: a pop-up when an automatic run finishes or needs attention.",
            "- To sync while nobody is signed in, click \"Copy command for Task Scheduler\" on the Auto page and paste it into a Windows Task Scheduler task set to \"Run whether user is logged on or not\".",
            "# Scripts and actions",
            "The Scripts & Actions page can run a program before Analyze (if it fails, the job stops), after an Analyze-only run, and after the job. Start a command with errors: to run it only when there were errors or conflicts, or nowait: to not wait for it. Variables such as %JOBNAME%, %RESULT%, %CHANGED%, %ERRORS% and %TELAPSED% are filled in. When finished, the PC can sleep, hibernate or shut down, after a 60-second countdown you can cancel.",
            "# USB drives whose letter changes",
            "Write the folder as [DriveName]\\Folder, using the drive's name (volume label) in square brackets. For example, [BACKUP]\\Documents finds the drive named BACKUP whatever letter Windows gives it."),

        new("Cloud accounts",
            "Either side of a job can be a cloud folder. Synqra uses rclone (free, MIT license), which ships next to Synqra.exe.",
            "# Add an account",
            "Open Tools → Cloud accounts, click Add account…, pick the service and give the account a short name (for example onedrive or gdrive).",
            "- OneDrive, Dropbox, Box, pCloud: a console window opens and your browser asks you to sign in and allow access. When the console says Success, close it and click Refresh.",
            "- Google Drive: needs your own free Google client ID. See the Google Drive topic.",
            "- Nextcloud: your server address, user name and an app password (Nextcloud → Settings → Security → Devices & sessions → Create new app password).",
            "- WebDAV, SFTP, FTP: server address, user name and password.",
            "- S3, Backblaze B2, Wasabi, MEGA, Azure and 60+ more: choose Other (advanced) to use rclone's setup wizard.",
            "The Status column shows ✓ Ready, or Not signed in. If an account isn't signed in, select it and click Sign in again.",
            "# Use it in a job",
            "In the job editor, click Cloud… next to Left or Right folder, pick the account and browse to a folder (you can create one there). Or type account:Folder/Subfolder, for example gdrive:Backups/Laptop.",
            "Everything works the same on cloud folders: Analyze, two-way, backup, mirror, conflicts, move detection, history, restore, the safety stop and the bandwidth limit. Cloud-to-cloud jobs work too; the data passes through this PC.",
            "> Accounts are stored in rclone's config file (%APPDATA%\\rclone\\rclone.conf). Passwords there are obscured, not encrypted."),

        new("Google Drive",
            "Google limits the shared sign-in that rclone gives everyone, which causes \"Error 403: rate_limit_exceeded\". The fix is your own free Google client ID. It takes about 10 minutes, once.",
            "# Create your client ID",
            "- Go to https://console.cloud.google.com and sign in with your Google account.",
            "- Create a project (top bar → project list → New project), name it Synqra, and select it.",
            "- APIs & Services → Library: search for Google Drive API and click Enable.",
            "- APIs & Services → OAuth consent screen (Google Auth Platform): choose External, app name Synqra, your email as support and contact email. Under Audience, add your own Google address as a test user.",
            "- Publish the app (Audience → Publish app). Otherwise Google signs you out every 7 days. You don't need Google's verification for personal use.",
            "- APIs & Services → Credentials → Create credentials → OAuth client ID. Application type: Desktop app, name Synqra, Create.",
            "- Copy the Client ID (ends in .apps.googleusercontent.com) and the Client secret.",
            "# Add it to Synqra",
            "- Tools → Cloud accounts → Add account… → Google Drive.",
            "- Give the account a name (for example gdrive), paste the Client ID and Client secret, and click Connect. If an old account that isn't signed in is listed, remove it first.",
            "- A console window opens. Press Enter if it asks anything.",
            "- Sign in in the browser window that opens. Google warns that the app isn't verified: click Advanced → Go to Synqra (unsafe) → Continue. This is your own app, so it's safe. When the browser says Success, close the console and click Refresh.",
            "> Work or school Google accounts may block personal apps. If so, your administrator has to allow it.",
            "The full guide is also in \"Google Drive setup.txt\" next to Synqra.exe, and the Add account dialog's \"How do I get these?\" link opens it."),

        new("Job options",
            "Open a job's Options (double-click the job, or the Options button). Pages are listed on the left.",
            "# General",
            "- Create the left / right folder if it isn't found (off by default for two-way jobs, so an unplugged drive is never mistaken for an empty folder).",
            "- Move mode (Backup only): each file is deleted from the left after it's copied, to free space there.",
            "# Analyze",
            "- Symbolic links and junctions: skip them all, copy linked files but skip linked folders (default), or follow links into folders. Loops are detected.",
            "- Detect renamed / moved files: a renamed or moved file is moved on the other side instead of copied again.",
            "- Ignore whole-hour time shifts: stops daylight-saving changes and FAT drives from making every file look changed.",
            "- Check there is enough free space before copying.",
            "# Sync",
            "- Copy file creation time, and copy attributes (read-only, hidden, system, archive).",
            "- Safe copy, and verify every copy with a checksum.",
            "- Don't copy files that changed again between Analyze and Sync, and wait a number of seconds between Analyze and Sync.",
            "# Speed / Limits",
            "- Parallel copies: how many files copy at the same time (default 4). More helps with many small files; fewer is gentler on slow drives.",
            "- Bandwidth limit (KB/s): caps transfer speed so a sync doesn't hog a slow network or VPN. 0 = unlimited.",
            "- Retry after a dropped connection (default 60 seconds), and wait for locked files (minutes).",
            "- Forget sync history: makes Synqra forget what both sides looked like. The next run merges both folders and deletes nothing.",
            "# Jobs",
            "- Job → Duplicate makes a copy of a job to edit.",
            "- Delete Job removes the job only. Your files are never touched.",
            "- File → Export jobs / Import jobs saves or loads your jobs as a JSON file, for moving to another PC."),

        new("Themes",
            "Synqra has a light and a dark look.",
            "- Click the sun/moon button at the right end of the toolbar to switch between them.",
            "- Or choose Tools → Theme → Match Windows, Light or Dark.",
            "Match Windows follows your Windows setting (Settings → Personalization → Colors) and changes when Windows does. Your choice is remembered."),

        new("Command line",
            "Synqra.exe can run jobs without opening a window, which is handy with Windows Task Scheduler (including runs while you're signed out).",
            "- Synqra.exe --run \"Job name\"  runs one job",
            "- Synqra.exe --run-all  runs every job",
            "- --force  goes ahead even if the safety stop trips",
            "- Synqra.exe --minimized  starts in the system tray",
            "# Exit codes",
            "- 0: finished OK",
            "- 1: finished with errors",
            "- 2: stopped by the safety stop",
            "- 3: job not found",
            "Each run is written to the job's log, the same as runs started from the window."),

        new("Your data and privacy",
            "Synqra has no account and sends nothing to anyone. Files go directly between your folders and the cloud services you connect.",
            "# Where things are kept",
            "- Jobs, settings, sync state and logs: %APPDATA%\\Synqra (Tools → Open data folder).",
            "- Old and deleted versions: a hidden .synqra\\history folder inside each synced folder.",
            "- Cloud accounts: rclone's config file, %APPDATA%\\rclone\\rclone.conf.",
            "# Portable mode",
            "Put an empty file named portable next to Synqra.exe. Everything is then kept in a data folder beside it, so you can run Synqra from a USB stick."),

        new("About",
            "Synqra: free file sync & backup for Windows.",
            $"Made by {Publisher}. Visit {PublisherUrl} for news and more tools.",
            $"© {DateTime.Now.Year} {Publisher}. All rights reserved.",
            "# Third-party software",
            "Cloud storage access uses rclone (https://rclone.org), © Nick Craig-Wood and contributors, MIT license. rclone.exe ships unmodified next to Synqra.exe; see NOTICE.txt in the rclone folder of the source.",
            "Synqra is built with .NET (MIT license)."),
    };
}
