using System.Diagnostics;
using Synqra.Core;

namespace Synqra.App;

/// <summary>Tools → Cloud accounts: connect OneDrive, Google Drive, Dropbox, Nextcloud, etc.</summary>
sealed class CloudAccountsForm : Form
{
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false };
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(10, 6, 10, 6), ForeColor = SystemColors.GrayText };

    internal record Provider(string Label, string Type, bool OAuth, string Hint);

    internal static readonly Provider[] Providers =
    {
        new("Microsoft OneDrive (personal or work/school)", "onedrive", true, "Sign in with your Microsoft account in the browser."),
        new("Google Drive", "drive", true, "Sign in with your Google account in the browser. Recommended: paste your own client ID below (Google often blocks rclone's shared one with \"rate_limit_exceeded\")."),
        new("Dropbox", "dropbox", true, "Sign in with your Dropbox account in the browser."),
        new("Box", "box", true, "Sign in with your Box account in the browser."),
        new("pCloud", "pcloud", true, "Sign in with your pCloud account in the browser."),
        new("Nextcloud", "nextcloud", false, "Server address, user name, and an app password (Nextcloud → Settings → Security → Devices & sessions)."),
        new("ownCloud / other WebDAV server", "webdav", false, "WebDAV address, user name and password."),
        new("SFTP (SSH server, NAS)", "sftp", false, "Host, user name and password."),
        new("FTP / FTPS", "ftp", false, "Host, user name and password."),
        new("Other: S3, Backblaze B2, Wasabi, MEGA, Azure… (advanced setup)", "", false, "Opens rclone's own setup wizard in a console window."),
    };

    public CloudAccountsForm()
    {
        Text = "Cloud accounts";
        Font = new Font("Segoe UI", 9f);
        Size = new Size(720, 460);
        StartPosition = FormStartPosition.CenterParent;
        Icon = AppIcon.Get();
        ShowInTaskbar = false;

        _list.Columns.Add("Account name (use as  name:folder  in a job)", 250);
        _list.Columns.Add("Service", 230);
        _list.Columns.Add("Status", 200);

        var add = new Button { Text = "Add account…", AutoSize = true };
        var remove = new Button { Text = "Remove", AutoSize = true };
        var advanced = new Button { Text = "Advanced (rclone config)…", AutoSize = true };
        var refresh = new Button { Text = "Refresh", AutoSize = true };
        var reconnect = new Button { Text = "Sign in again", AutoSize = true };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(6) };
        bar.Controls.AddRange(new Control[] { add, reconnect, remove, advanced, refresh });
        Controls.Add(_list); Controls.Add(bar); Controls.Add(_status);

        add.Click += (_, _) => AddAccount();
        remove.Click += (_, _) => RemoveAccount();
        reconnect.Click += (_, _) => Reconnect();
        advanced.Click += (_, _) => { try { Rclone.StartAdvancedConfig(); _status.Text = "Finish in the console window, then click Refresh."; } catch (Exception ex) { Error(ex); } };
        refresh.Click += (_, _) => Reload();
        Activated += (_, _) => Reload();
        Shown += (_, _) =>
        {
            if (!Rclone.IsAvailable)
                _status.Text = "rclone.exe was not found next to Synqra.exe, so cloud accounts are unavailable. Download it free from rclone.org and put rclone.exe beside Synqra.exe.";
        };
        Theme.Attach(this);
    }

    bool _loading;
    void Reload()
    {
        if (_loading || !Rclone.IsAvailable) return;
        _loading = true;
        try
        {
            var remotes = Rclone.ListRemotes();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var r in remotes)
            {
                var label = Providers.FirstOrDefault(p => p.Type == r.Type)?.Label ?? r.Type;
                if (r.Type == "webdav") label = "WebDAV / Nextcloud";
                var status = Rclone.NeedsSignIn(r) ? "⚠ Not signed in: click Sign in again" : "✓ Ready";
                _list.Items.Add(new ListViewItem(new[] { r.Name, label, status }) { Tag = r, ForeColor = status.StartsWith("⚠") ? Color.FromArgb(180, 83, 9) : SystemColors.WindowText });
            }
            _list.EndUpdate();
            if (remotes.Count == 0) _status.Text = "No cloud accounts yet. Click Add account.";
            else _status.Text = "In a job, use  name:  for the whole account, or  name:Folder/Sub  for a folder. Or click Cloud… in the job editor to browse.";
        }
        catch (Exception ex) { _status.Text = "Could not read accounts: " + ex.Message; }
        finally { _loading = false; }
    }

    void AddAccount()
    {
        if (!Rclone.IsAvailable) return;
        using var pick = new AddAccountForm(Rclone.ListRemotes().Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        var p = pick.Choice;
        try
        {
            if (p.Type == "") { Rclone.StartAdvancedConfig(); _status.Text = "Finish setup in the console window, then click Refresh."; return; }
            if (p.OAuth && pick.Parameters != null)
            {
                // Own client ID (e.g. Google): save the account first, then sign in, so the secret never goes on a command line.
                Rclone.CreateRemote(pick.AccountName, p.Type, pick.Parameters);
                Rclone.StartReconnect(pick.AccountName);
                _status.Text = $"A console window opened. Press Enter if it asks anything; your browser will ask you to sign in. Google may say the app isn't verified: click Advanced → Go to (your app). When it says Success, close the console and click Refresh.";
                Reload();
                return;
            }
            if (p.OAuth)
            {
                if (p.Type == "drive" && MessageBox.Show(this,
                        "Google often blocks rclone's shared sign-in key with \"Error 403: rate_limit_exceeded\".\n\nUsing your own free client ID avoids that. See 'How do I get these?' in the Add account window.\n\nTry the shared key anyway?",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                Rclone.StartInteractiveCreate(pick.AccountName, p.Type);
                _status.Text = $"A console window opened. Your browser will ask you to sign in to {p.Label.Split(' ')[0]}. When it says Success, close the console and click Refresh.";
                return;
            }
            Rclone.CreateRemote(pick.AccountName, pick.RcloneType, pick.Parameters);
            // Check that it works.
            try { Rclone.ListFolders(pick.AccountName + ":", ""); _status.Text = $"Connected '{pick.AccountName}'."; }
            catch (Exception ex) { _status.Text = $"Saved '{pick.AccountName}', but it couldn't connect: {ex.Message}"; }
            Reload();
        }
        catch (Exception ex) { Error(ex); }
    }

    void Reconnect()
    {
        if (_list.SelectedItems.Count == 0) { _status.Text = "Select an account first."; return; }
        var r = (Rclone.Remote)_list.SelectedItems[0].Tag;
        try
        {
            Rclone.StartReconnect(r.Name);
            _status.Text = $"Sign in to '{r.Name}' in the browser. When it says Success, close the console and click Refresh.";
        }
        catch (Exception ex) { Error(ex); }
    }

    void RemoveAccount()
    {
        if (_list.SelectedItems.Count == 0) return;
        var r = (Rclone.Remote)_list.SelectedItems[0].Tag;
        if (MessageBox.Show(this, $"Remove the account '{r.Name}' from this PC?\n\nNothing in the cloud is deleted. Jobs that use '{r.Name}:' will stop working until you add it again.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try { Rclone.DeleteRemote(r.Name); Reload(); } catch (Exception ex) { Error(ex); }
    }

    void Error(Exception ex) => MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
}

sealed class AddAccountForm : Form
{
    readonly ComboBox _provider = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    readonly TextBox _name = new() { Width = 200 }, _host = new() { Width = 420 }, _user = new() { Width = 200 }, _pass = new() { Width = 200, UseSystemPasswordChar = true };
    readonly Label _hint = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText };
    readonly Label _hostLabel = new() { Text = "Server", AutoSize = true };
    readonly TableLayoutPanel _creds = new() { AutoSize = true, ColumnCount = 2 };
    readonly TableLayoutPanel _google = new() { AutoSize = true, ColumnCount = 2 };
    readonly TextBox _clientId = new() { Width = 420, PlaceholderText = "1234567890-abc….apps.googleusercontent.com" }, _clientSecret = new() { Width = 260, UseSystemPasswordChar = true };
    readonly HashSet<string> _existing;

    public CloudAccountsForm.Provider Choice => CloudAccountsForm.Providers[_provider.SelectedIndex];
    public string AccountName => _name.Text.Trim();
    public string RcloneType { get; private set; }
    public Dictionary<string, string> Parameters { get; private set; }

    public AddAccountForm(HashSet<string> existing)
    {
        _existing = existing;
        Text = "Add cloud account";
        Font = new Font("Segoe UI", 9f);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        Icon = AppIcon.Get();

        foreach (var p in CloudAccountsForm.Providers) _provider.Items.Add(p.Label);
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(12), Dock = DockStyle.Fill };
        void Row(TableLayoutPanel tb, Control l, Control c) { int r = tb.RowCount++; tb.Controls.Add(l, 0, r); tb.Controls.Add(c, 1, r); l.Margin = new Padding(3, 7, 8, 3); }
        Row(t, new Label { Text = "Service", AutoSize = true }, _provider);
        Row(t, new Label { Text = "Account name", AutoSize = true }, _name);
        Row(t, new Label(), _hint);
        Row(_creds, _hostLabel, _host);
        Row(_creds, new Label { Text = "User name", AutoSize = true }, _user);
        Row(_creds, new Label { Text = "Password", AutoSize = true }, _pass);
        Row(t, new Label(), _creds);
        Row(_google, new Label { Text = "Client ID", AutoSize = true }, _clientId);
        Row(_google, new Label { Text = "Client secret", AutoSize = true }, _clientSecret);
        var how = new LinkLabel { Text = "How do I get these? (free, about 10 minutes)", AutoSize = true };
        how.LinkClicked += (_, _) => OpenGuide();
        Row(_google, new Label(), how);
        Row(t, new Label(), _google);
        var ok =new Button { Text = "Connect", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        bar.Controls.Add(cancel); bar.Controls.Add(ok);
        Row(t, new Label(), bar);
        Controls.Add(t);
        AcceptButton = ok; CancelButton = cancel;

        _provider.SelectedIndexChanged += (_, _) => UpdateUi();
        _provider.SelectedIndex = 0;
        ok.Click += (_, _) => { if (!Validate2()) DialogResult = DialogResult.None; };
        Theme.Attach(this);
    }

    void UpdateUi()
    {
        var p = Choice;
        _hint.Text = p.Hint;
        _creds.Visible = !p.OAuth && p.Type != "";
        _google.Visible = p.Type == "drive";
        _hostLabel.Text = p.Type is "nextcloud" ? "Server address" : p.Type == "webdav" ? "WebDAV URL" : "Host";
        _host.PlaceholderText = p.Type switch { "nextcloud" => "https://cloud.example.com", "webdav" => "https://server/remote.php/webdav/", _ => "nas.local or 192.168.1.10" };
        if (string.IsNullOrWhiteSpace(_name.Text) || CloudAccountsForm.Providers.Any(x => SuggestName(x) == _name.Text))
            _name.Text = SuggestName(p);
    }

    string SuggestName(CloudAccountsForm.Provider p)
    {
        var baseName = p.Type switch { "drive" => "gdrive", "" => "cloud", _ => p.Type };
        var n = baseName; int i = 2;
        while (_existing.Contains(n)) n = baseName + i++;
        return n;
    }

    bool Validate2()
    {
        var name = AccountName;
        if (name.Length < 2 || !name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
            return Fail("Account names need 2+ letters or numbers (dashes and underscores are OK, no spaces).");
        if (_existing.Contains(name)) return Fail("There's already an account with that name.");
        var p = Choice;
        Parameters = null;
        if (p.Type == "drive")
        {
            var id = _clientId.Text.Trim(); var secret = _clientSecret.Text.Trim();
            if (id.Length > 0 || secret.Length > 0)
            {
                if (!id.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
                    return Fail("That doesn't look like a Google client ID. It should end in .apps.googleusercontent.com");
                if (secret.Length == 0) return Fail("Paste the client secret too (it's shown next to the client ID in Google Cloud Console).");
                RcloneType = "drive";
                Parameters = new() { ["client_id"] = id, ["client_secret"] = secret, ["scope"] = "drive" };
            }
            return true;
        }
        if (p.OAuth || p.Type == "") return true;
        if (string.IsNullOrWhiteSpace(_host.Text) || string.IsNullOrWhiteSpace(_user.Text)) return Fail("Fill in the server and user name.");
        var host = _host.Text.Trim();
        switch (p.Type)
        {
            case "nextcloud":
                if (!host.StartsWith("http")) host = "https://" + host;
                RcloneType = "webdav";
                Parameters = new() { ["url"] = $"{host.TrimEnd('/')}/remote.php/dav/files/{Uri.EscapeDataString(_user.Text.Trim())}/", ["vendor"] = "nextcloud", ["user"] = _user.Text.Trim(), ["pass"] = _pass.Text };
                break;
            case "webdav":
                RcloneType = "webdav";
                Parameters = new() { ["url"] = host, ["vendor"] = "other", ["user"] = _user.Text.Trim(), ["pass"] = _pass.Text };
                break;
            default:
                RcloneType = p.Type;
                Parameters = new() { ["host"] = host, ["user"] = _user.Text.Trim(), ["pass"] = _pass.Text };
                break;
        }
        return true;
    }

    bool Fail(string m) { MessageBox.Show(this, m, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }

    internal static void OpenGuide()
    {
        var guide = Path.Combine(AppContext.BaseDirectory, "Google Drive setup.txt");
        if (File.Exists(guide)) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{guide}\"") { UseShellExecute = true });
        else Process.Start(new ProcessStartInfo("https://rclone.org/drive/#making-your-own-client-id") { UseShellExecute = true });
    }
}

/// <summary>Pick a folder in a cloud account. Returns e.g. "gdrive:Backups/Laptop".</summary>
sealed class CloudFolderPicker : Form
{
    readonly ComboBox _account = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly TextBox _path = new() { Dock = DockStyle.Fill, ReadOnly = true };
    public string Result { get; private set; }

    public CloudFolderPicker(string current)
    {
        Text = "Choose a cloud folder";
        Font = new Font("Segoe UI", 9f);
        Size = new Size(560, 540);
        StartPosition = FormStartPosition.CenterParent;
        Icon = AppIcon.Get();
        ShowInTaskbar = false;

        var accounts = new Button { Text = "Accounts…", AutoSize = true };
        var newFolder = new Button { Text = "New folder…", AutoSize = true };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[] { new Label { Text = "Account", AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, _account, accounts, newFolder });
        var ok = new Button { Text = "Use this folder", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 44, ColumnCount = 3, Padding = new Padding(6) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.Controls.Add(_path, 0, 0); bottom.Controls.Add(ok, 1, 0); bottom.Controls.Add(cancel, 2, 0);
        Controls.Add(_tree); Controls.Add(top); Controls.Add(bottom);
        AcceptButton = ok; CancelButton = cancel;

        _account.SelectedIndexChanged += (_, _) => LoadRoot();
        _tree.BeforeExpand += (_, e) => Expand(e.Node);
        _tree.AfterSelect += (_, _) => _path.Text = Spec(_tree.SelectedNode);
        accounts.Click += (_, _) => { using var f = new CloudAccountsForm(); f.ShowDialog(this); LoadAccounts(null); };
        newFolder.Click += (_, _) => NewFolder();
        ok.Click += (_, _) => { if (string.IsNullOrEmpty(_path.Text)) DialogResult = DialogResult.None; else Result = _path.Text; };
        Shown += (_, _) => LoadAccounts(current);
        Theme.Attach(this);
    }

    string Account => _account.SelectedItem as string;
    string Spec(TreeNode n) => n == null ? (Account == null ? "" : Account + ":") : Account + ":" + (string)n.Tag;

    void LoadAccounts(string current)
    {
        try
        {
            var names = Rclone.ListRemotes().Select(r => r.Name).ToList();
            _account.Items.Clear();
            foreach (var n in names) _account.Items.Add(n);
            if (names.Count == 0) { _path.Text = ""; MessageBox.Show(this, "No cloud accounts yet. Click Accounts… to connect one.", Text); return; }
            var want = current != null && Backends.IsCloud(current) ? Backends.RemoteName(current) : null;
            _account.SelectedIndex = Math.Max(0, names.FindIndex(n => n.Equals(want, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
    }

    void LoadRoot()
    {
        _tree.Nodes.Clear();
        _path.Text = Spec(null);
        Fill(_tree.Nodes, "");
    }

    void Fill(TreeNodeCollection nodes, string parent)
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (var name in Rclone.ListFolders(Account + ":", parent))
            {
                if (name == FileFilter.MetaFolder) continue;
                var path = parent.Length == 0 ? name : parent + "/" + name;
                var node = new TreeNode(name) { Tag = path };
                node.Nodes.Add(new TreeNode("…") { Tag = null });
                nodes.Add(node);
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        finally { Cursor = Cursors.Default; }
    }

    void Expand(TreeNode n)
    {
        if (n.Nodes.Count == 1 && n.Nodes[0].Tag == null)
        {
            n.Nodes.Clear();
            Fill(n.Nodes, (string)n.Tag);
        }
    }

    void NewFolder()
    {
        if (Account == null) return;
        var name = Microsoft.VisualBasic.Interaction.InputBox("Folder name:", "New folder", "Synqra");
        if (string.IsNullOrWhiteSpace(name)) return;
        var parent = _tree.SelectedNode?.Tag as string ?? "";
        var path = parent.Length == 0 ? name.Trim() : parent + "/" + name.Trim();
        try
        {
            Rclone.Call("operations/mkdir", new { fs = Account + ":", remote = path });
            var node = new TreeNode(name.Trim()) { Tag = path };
            (_tree.SelectedNode?.Nodes ?? _tree.Nodes).Add(node);
            _tree.SelectedNode = node;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
    }
}
