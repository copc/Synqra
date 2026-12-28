using System.Runtime.InteropServices;
using Synqra.Core;

namespace Synqra.App;

/// <summary>What the folder panel shows about one side of a job.</summary>
sealed class SideInfo
{
    public string Caption = "", Path = "", Kind = "drive", Detail = "";
    public long? Free, Total;
    public bool Missing;

    /// <summary>Looks up drive type and free space. Can be slow on network paths, so call it off the UI thread.</summary>
    public static SideInfo Probe(string caption, string spec)
    {
        var s = new SideInfo { Caption = caption, Path = spec ?? "" };
        try
        {
            if (string.IsNullOrWhiteSpace(spec)) { s.Missing = true; s.Detail = "No folder chosen"; return s; }
            if (Backends.IsCloud(spec)) { s.Kind = "cloud"; s.Detail = "Cloud account: " + Backends.RemoteName(spec); return s; }
            var path = PathResolver.Resolve(spec);
            if (path == null) { s.Missing = true; s.Kind = "usb"; s.Detail = "Drive not connected"; return s; }
            s.Path = spec.StartsWith("[") ? $"{spec}   ({path})" : path;
            if (path.StartsWith(@"\\")) s.Kind = "server";
            else
            {
                var root = System.IO.Path.GetPathRoot(path);
                if (!string.IsNullOrEmpty(root))
                {
                    var d = new DriveInfo(root);
                    s.Kind = d.DriveType switch { DriveType.Removable => "usb", DriveType.Network => "server", _ => "drive" };
                    if (d.IsReady) s.Detail = $"{(d.DriveType == DriveType.Removable ? "USB" : d.DriveType == DriveType.Network ? "Network" : "Local")} {root.TrimEnd('\\')}  {d.DriveFormat}" + (string.IsNullOrEmpty(d.VolumeLabel) ? "" : $"  \"{d.VolumeLabel}\"");
                }
            }
            if (!Directory.Exists(path)) { s.Missing = true; s.Detail = (s.Detail + "  · folder not found").Trim(' ', '·'); return s; }
            if (GetDiskFreeSpaceEx(path.EndsWith('\\') ? path : path + "\\", out var free, out var total, out _)) { s.Free = (long)free; s.Total = (long)total; }
            if (s.Detail == "" && s.Kind == "server") s.Detail = "Network share";
        }
        catch (Exception ex) { s.Detail = ex.Message; }
        return s;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetDiskFreeSpaceEx(string dir, out ulong freeToCaller, out ulong total, out ulong totalFree);
}

/// <summary>The strip above the file list: job title, then a card for each side with its drive type and free space, and the direction between them.</summary>
sealed class FolderPanel : Control
{
    public string Title = "", Subtitle = "";
    public SideInfo LeftSide, RightSide;
    public SyncMode Mode;
    public long NeedRight, NeedLeft;

    public FolderPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Height = 118;
        Font = new Font("Segoe UI", 9f);
    }

    float S => DeviceDpi / 96f;

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(p.Header);
        int pad = (int)(12 * S);
        using var titleFont = new Font("Segoe UI Semibold", 11f);
        TextRenderer.DrawText(g, Title, titleFont, new Rectangle(pad, (int)(6 * S), Width - 2 * pad, (int)(24 * S)), p.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
        var tw = TextRenderer.MeasureText(g, Title, titleFont).Width;
        TextRenderer.DrawText(g, Subtitle, Font, new Rectangle(pad + tw + (int)(10 * S), (int)(6 * S), Math.Max(0, Width - tw - 3 * pad), (int)(24 * S)), p.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
        if (LeftSide == null || RightSide == null) return;

        int top = (int)(34 * S), h = Height - top - (int)(8 * S);
        int arrowW = (int)(56 * S);
        int cardW = (Width - 2 * pad - arrowW) / 2;
        Card(g, new Rectangle(pad, top, cardW, h), LeftSide, NeedLeft);
        Card(g, new Rectangle(pad + cardW + arrowW, top, cardW, h), RightSide, NeedRight);
        var glyph = Mode == SyncMode.TwoWay ? "twoway" : "arrowright";
        int a = (int)(30 * S);
        g.DrawImage(Icons.Plain(glyph, Mode == SyncMode.TwoWay ? Icons.Blue : Icons.Green, a), pad + cardW + (arrowW - a) / 2, top + (h - a) / 2, a, a);
    }

    void Card(Graphics g, Rectangle r, SideInfo s, long need)
    {
        var p = Theme.Current;
        using (var b = new SolidBrush(p.Surface)) g.FillRectangle(b, r);
        using (var pen = new Pen(p.Border)) g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        int ic = (int)(36 * S), x = r.X + (int)(10 * S);
        var color = s.Missing ? Icons.Gray : s.Kind switch { "cloud" => Icons.Sky, "server" => Icons.Indigo, "usb" => Icons.Amber, _ => Icons.Slate };
        g.DrawImage(Icons.Plain(s.Kind, color, ic), x, r.Y + (int)(8 * S), ic, ic);
        int tx = x + ic + (int)(10 * S), tw = r.Right - tx - (int)(8 * S);
        int y = r.Y + (int)(6 * S), line = (int)(18 * S);
        using (var bf = new Font(Font, FontStyle.Bold)) TextRenderer.DrawText(g, s.Caption, bf, new Rectangle(tx, y, tw, line), p.Muted, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, s.Path, Font, new Rectangle(tx, y + line, tw, line), p.Text, TextFormatFlags.NoPrefix | TextFormatFlags.PathEllipsis);
        TextRenderer.DrawText(g, s.Detail, Font, new Rectangle(tx, y + 2 * line, tw, line), s.Missing ? p.Warn : p.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (s.Total is long total && total > 0 && s.Free is long free)
        {
            int by = y + 3 * line + (int)(3 * S), bw = Math.Clamp(tw - (int)(290 * S), (int)(40 * S), (int)(170 * S)), bh = (int)(6 * S);
            using (var back = new SolidBrush(p.Border)) g.FillRectangle(back, tx, by, bw, bh);
            double used = 1 - (double)free / total;
            bool tight = need > free;
            using (var fill = new SolidBrush(tight ? Icons.Red : used > 0.9 ? Icons.Amber : Icons.Blue)) g.FillRectangle(fill, tx, by, (int)(bw * used), bh);
            var text = $"Free {Util.FormatBytes(free)} of {Util.FormatBytes(total)}" + (need > 0 ? $"  ·  needs {Util.FormatBytes(need)}" : "");
            int lx = tx + bw + (int)(8 * S);
            TextRenderer.DrawText(g, text, Font, new Rectangle(lx, by - (int)(6 * S), Math.Max(0, r.Right - lx - (int)(6 * S)), line), tight ? p.Error : p.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
}

/// <summary>Big progress display while a job runs: "47% Syncing: 225 of 480 files", a thick bar, and elapsed / remaining / average speed.</summary>
sealed class ProgressPanel : Control
{
    public string Headline = "", Detail = "", RightText = "";
    public int Percent; public bool Indeterminate;
    int _phase;
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 40 };

    public ProgressPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Height = 74; Font = new Font("Segoe UI", 9f);
        _anim.Tick += (_, _) => { if (Indeterminate && Visible) { _phase = (_phase + 6) % 1000; Invalidate(); } };
        _anim.Start();
    }

    protected override void Dispose(bool disposing) { if (disposing) _anim.Dispose(); base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(p.Header);
        float s = DeviceDpi / 96f;
        int pad = (int)(12 * s);
        using var big = new Font("Segoe UI Semilight", 13f);
        TextRenderer.DrawText(g, Headline, big, new Rectangle(pad, (int)(4 * s), Width / 2, (int)(28 * s)), p.Text, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, RightText, Font, new Rectangle(Width / 2, (int)(4 * s), Width / 2 - pad, (int)(28 * s)), p.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        var bar = new Rectangle(pad, (int)(36 * s), Width - 2 * pad, (int)(14 * s));
        using (var back = new SolidBrush(p.Border)) g.FillRectangle(back, bar);
        using (var fill = new SolidBrush(Icons.Green))
        {
            if (Indeterminate)
            {
                int w = bar.Width / 4, x = bar.X + (int)((bar.Width + w) * (_phase / 1000.0)) - w;
                var seg = Rectangle.Intersect(bar, new Rectangle(x, bar.Y, w, bar.Height));
                g.FillRectangle(fill, seg);
            }
            else g.FillRectangle(fill, bar.X, bar.Y, (int)(bar.Width * Math.Clamp(Percent, 0, 100) / 100.0), bar.Height);
        }
        TextRenderer.DrawText(g, Detail, Font, new Rectangle(pad, bar.Bottom + (int)(3 * s), Width - 2 * pad, (int)(18 * s)), p.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.PathEllipsis);
    }
}
