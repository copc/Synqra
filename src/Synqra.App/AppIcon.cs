using System.Drawing.Drawing2D;

namespace Synqra.App;

static class AppIcon
{
    static Icon _icon;

    public static Icon Get()
    {
        if (_icon != null) return _icon;
        try
        {
            using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico");
            if (s != null) return _icon = new Icon(s);
        }
        catch { }
        return _icon = SystemIcons.Application;
    }

    /// <summary>Draws the Synqra mark: two arrows chasing each other on a blue tile.</summary>
    public static Bitmap Draw(int size, Color? tile = null)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float r = size * 0.22f;
        using (var path = new GraphicsPath())
        {
            path.AddArc(0, 0, r * 2, r * 2, 180, 90);
            path.AddArc(size - r * 2 - 1, 0, r * 2, r * 2, 270, 90);
            path.AddArc(size - r * 2 - 1, size - r * 2 - 1, r * 2, r * 2, 0, 90);
            path.AddArc(0, size - r * 2 - 1, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var b = new LinearGradientBrush(new Rectangle(0, 0, size, size), tile ?? Color.FromArgb(37, 99, 235), Color.FromArgb(14, 116, 144), 45f);
            g.FillPath(b, path);
        }
        float pw = Math.Max(1.5f, size * 0.1f);
        float m = size * 0.24f;
        var rect = new RectangleF(m, m, size - 2 * m, size - 2 * m);
        using var pen = new Pen(Color.White, pw) { StartCap = LineCap.Round };
        pen.CustomEndCap = new AdjustableArrowCap(2.2f, 2.2f, true);
        g.DrawArc(pen, rect, 200, 140);
        g.DrawArc(pen, rect, 20, 140);
        return bmp;
    }
}
