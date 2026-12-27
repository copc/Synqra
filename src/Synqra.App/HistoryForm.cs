using System.Diagnostics;
using Synqra.Core;

namespace Synqra.App;

/// <summary>Browse saved versions of overwritten and deleted files (local or cloud), and put them back.</summary>
sealed class HistoryForm : Form
{
    readonly SyncJob _job;
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
    readonly TextBox _search = new() { PlaceholderText = "Search file names…", Width = 280 };
    readonly Label _count = new() { AutoSize = true, Padding = new Padding(10, 6, 0, 0) };
    readonly Dictionary<string, IBackend> _sides = new();
    List<HistoryItem> _all = new();

    public HistoryForm(SyncJob job)
    {
        _job = job;
        Text = $"History / Restore: {job.Name}";
        Font = new Font("Segoe UI", 9f);
        Size = new Size(980, 600);
        StartPosition = FormStartPosition.CenterParent;
        Icon = AppIcon.Get();

        _list.Columns.Add("Saved", 150); _list.Columns.Add("Side", 60); _list.Columns.Add("File", 520); _list.Columns.Add("Size", 90, HorizontalAlignment.Right);

        var restore = new Button { Text = "Restore to original place", AutoSize = true };
        var restoreTo = new Button { Text = "Restore to…", AutoSize = true };
        var open = new Button { Text = "Show in Explorer", AutoSize = true };
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[] { _search, restore, restoreTo, open, _count });
        Controls.Add(_list); Controls.Add(top);

        _search.TextChanged += (_, _) => Fill();
        restore.Click += (_, _) => Restore(false);
        restoreTo.Click += (_, _) => Restore(true);
        open.Click += (_, _) =>
        {
            if (Selected().FirstOrDefault() is not { } i) return;
            if (File.Exists(i.FullPath)) Process.Start("explorer.exe", $"/select,\"{i.FullPath}\"");
            else MessageBox.Show(this, "This version is stored in the cloud. Use 'Restore to…' to save a copy on this PC.", Text);
        };
        _list.DoubleClick += (_, _) => { if (Selected().FirstOrDefault() is { } i && File.Exists(i.FullPath)) Process.Start(new ProcessStartInfo(i.FullPath) { UseShellExecute = true }); };
        Shown += async (_, _) => await Reload();
        Theme.Attach(this);
    }

    async Task Reload()
    {
        _count.Text = "Loading…";
        try
        {
            _all = await Task.Run(() =>
            {
                var items = new List<HistoryItem>();
                foreach (var (side, path) in new[] { ("Left", _job.LeftPath), ("Right", _job.RightPath) })
                {
                    var fs = Backends.FromJobPath(path);
                    if (fs == null) continue;
                    try
                    {
                        if (!fs.Exists()) continue;
                        _sides[side] = fs;
                        items.AddRange(fs.ListHistory(side));
                    }
                    catch { }
                }
                return items.OrderByDescending(i => i.Saved).ThenBy(i => i.Rel).ToList();
            });
        }
        catch (Exception ex) { _count.Text = ex.Message; return; }
        Fill();
    }

    void Fill()
    {
        var q = _search.Text.Trim();
        var items = string.IsNullOrEmpty(q) ? _all : _all.Where(i => i.Rel.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var i in items.Take(5000))
            _list.Items.Add(new ListViewItem(new[] { i.Saved.ToString("yyyy-MM-dd HH:mm:ss"), i.Side, i.Rel, Util.FormatBytes(i.Size) }) { Tag = i });
        _list.EndUpdate();
        _count.Text = items.Count == 0 ? "No saved versions yet." : $"{items.Count:N0} saved versions" + (items.Count > 5000 ? " (showing newest 5,000; search to narrow)" : "");
    }

    List<HistoryItem> Selected() => _list.SelectedItems.Cast<ListViewItem>().Select(x => (HistoryItem)x.Tag).ToList();

    async void Restore(bool chooseFolder)
    {
        var sel = Selected();
        if (sel.Count == 0) { MessageBox.Show(this, "Select one or more files first.", Text); return; }
        string folder = null;
        if (chooseFolder)
        {
            using var d = new FolderBrowserDialog { Description = "Restore selected files into…", UseDescriptionForTitle = true };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            folder = d.SelectedPath;
        }
        else if (MessageBox.Show(this, $"Put {sel.Count} file(s) back where they were? Any current file with the same name is saved to history first, so nothing is lost.", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;

        _count.Text = "Restoring…";
        var errors = new List<string>();
        int ok = await Task.Run(() =>
        {
            int n = 0;
            foreach (var i in sel)
            {
                try
                {
                    var fs = _sides[i.Side];
                    if (folder == null) fs.RestoreHistory(i);
                    else fs.CopyHistoryTo(i, Path.Combine(folder, i.Rel));
                    n++;
                }
                catch (Exception ex) { lock (errors) errors.Add($"{i.Rel}: {ex.Message}"); }
            }
            return n;
        });
        MessageBox.Show(this, $"Restored {ok} file(s)." + (errors.Count > 0 ? "\n\nProblems:\n" + string.Join("\n", errors.Take(10)) : "") +
            (folder == null && _job.Mode == SyncMode.TwoWay ? "\n\nRun the job to sync the restored files to the other side." : ""), Text);
        await Reload();
    }
}
