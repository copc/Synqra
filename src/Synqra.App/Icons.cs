using System.Drawing.Drawing2D;

namespace Synqra.App;

/// <summary>
/// Synqra's icon set, drawn in code so it stays sharp at any display scaling and needs no image files.
/// Glyphs are drawn in a 0..1 box. "Badge" icons put a white glyph on a colored circle (toolbar);
/// plain icons draw the glyph in one color (lists, menus, sidebar).
/// </summary>
static class Icons
{
    public static readonly Color Blue = Color.FromArgb(37, 99, 235), Sky = Color.FromArgb(14, 165, 233), Green = Color.FromArgb(22, 163, 74),
        Red = Color.FromArgb(220, 38, 38), Amber = Color.FromArgb(217, 119, 6), Purple = Color.FromArgb(147, 51, 234),
        Slate = Color.FromArgb(100, 116, 139), Teal = Color.FromArgb(13, 148, 136), Gray = Color.FromArgb(148, 163, 184), Indigo = Color.FromArgb(79, 70, 229);

    static readonly Dictionary<string, Bitmap> Cache = new();

    /// <summary>A white glyph on a colored circle.</summary>
    public static Bitmap Badge(string glyph, Color circle, int size) => Get($"b:{glyph}:{circle.ToArgb()}:{size}", size, g =>
    {
        using (var br = new LinearGradientBrush(new RectangleF(0, 0, 1, 1), Lighten(circle, 0.18f), circle, 90f))
            g.FillEllipse(br, 0.03f, 0.03f, 0.94f, 0.94f);
        g.TranslateTransform(0.2f, 0.2f); g.ScaleTransform(0.6f, 0.6f);
        Draw(g, glyph, Color.White, 0.13f);
    });

    /// <summary>A glyph drawn in one color on a transparent background.</summary>
    public static Bitmap Plain(string glyph, Color color, int size) => Get($"p:{glyph}:{color.ToArgb()}:{size}", size, g =>
    {
        g.TranslateTransform(0.06f, 0.06f); g.ScaleTransform(0.88f, 0.88f);
        Draw(g, glyph, color, size <= 16 ? 0.14f : 0.11f);
    });

    static Bitmap Get(string key, int size, Action<Graphics> paint)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var b)) return b;
            b = new Bitmap(size, size);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size, size);
                paint(g);
            }
            return Cache[key] = b;
        }
    }

    static Color Lighten(Color c, float f) => Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * f), (int)(c.G + (255 - c.G) * f), (int)(c.B + (255 - c.B) * f));

    static Pen P(Color c, float w) => new(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    static void Arrow(Graphics g, Pen pen, PointF from, PointF to, float head)
    {
        g.DrawLine(pen, from, to);
        var ang = Math.Atan2(to.Y - from.Y, to.X - from.X);
        PointF H(double d) => new(to.X - head * (float)Math.Cos(ang + d), to.Y - head * (float)Math.Sin(ang + d));
        g.DrawLines(pen, new[] { H(0.6), to, H(-0.6) });
    }

    static void ArcArrow(Graphics g, Pen pen, RectangleF r, float start, float sweep, float head)
    {
        g.DrawArc(pen, r, start, sweep);
        double end = (start + sweep) * Math.PI / 180;
        var cx = r.X + r.Width / 2; var cy = r.Y + r.Height / 2; var rad = r.Width / 2;
        var tip = new PointF(cx + rad * (float)Math.Cos(end), cy + rad * (float)Math.Sin(end));
        double tangent = end + (sweep > 0 ? Math.PI / 2 : -Math.PI / 2);
        PointF H(double d) => new(tip.X - head * (float)Math.Cos(tangent + d), tip.Y - head * (float)Math.Sin(tangent + d));
        g.DrawLines(pen, new[] { H(0.65), tip, H(-0.65) });
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Draws a named glyph into the unit box.</summary>
    static void Draw(Graphics g, string name, Color c, float w)
    {
        using var pen = P(c, w);
        using var br = new SolidBrush(c);
        switch (name)
        {
            case "plus":
                g.DrawLine(pen, 0.5f, 0.12f, 0.5f, 0.88f); g.DrawLine(pen, 0.12f, 0.5f, 0.88f, 0.5f); break;
            case "minus":
                g.DrawLine(pen, 0.15f, 0.5f, 0.85f, 0.5f); break;
            case "gear":
            {
                for (int i = 0; i < 8; i++)
                {
                    var st = g.Save();
                    g.TranslateTransform(0.5f, 0.5f); g.RotateTransform(i * 45); g.FillRectangle(br, -0.08f, -0.5f, 0.16f, 0.2f); g.Restore(st);
                }
                using var ring = P(c, w * 1.6f);
                g.DrawEllipse(ring, 0.24f, 0.24f, 0.52f, 0.52f);
                break;
            }
            case "pencil":
            {
                using var path = new GraphicsPath();
                path.AddPolygon(new[] { new PointF(0.18f, 0.82f), new PointF(0.22f, 0.62f), new PointF(0.66f, 0.18f), new PointF(0.82f, 0.34f), new PointF(0.38f, 0.78f) });
                g.DrawPath(pen, path); g.DrawLine(pen, 0.58f, 0.26f, 0.74f, 0.42f); break;
            }
            case "search":
                g.DrawEllipse(pen, 0.12f, 0.12f, 0.5f, 0.5f);
                using (var h = P(c, w * 1.4f)) g.DrawLine(h, 0.56f, 0.56f, 0.86f, 0.86f);
                break;
            case "sync":
                ArcArrow(g, pen, new RectangleF(0.14f, 0.14f, 0.72f, 0.72f), 200, 135, 0.2f);
                ArcArrow(g, pen, new RectangleF(0.14f, 0.14f, 0.72f, 0.72f), 20, 135, 0.2f);
                break;
            case "x":
                g.DrawLine(pen, 0.2f, 0.2f, 0.8f, 0.8f); g.DrawLine(pen, 0.8f, 0.2f, 0.2f, 0.8f); break;
            case "stop":
                g.FillRectangle(br, 0.24f, 0.24f, 0.52f, 0.52f); break;
            case "pause":
                g.FillRectangle(br, 0.22f, 0.16f, 0.18f, 0.68f); g.FillRectangle(br, 0.6f, 0.16f, 0.18f, 0.68f); break;
            case "play":
                g.FillPolygon(br, new[] { new PointF(0.26f, 0.14f), new PointF(0.86f, 0.5f), new PointF(0.26f, 0.86f) }); break;
            case "clock":
                g.DrawEllipse(pen, 0.08f, 0.08f, 0.84f, 0.84f);
                g.DrawLines(pen, new[] { new PointF(0.5f, 0.24f), new PointF(0.5f, 0.5f), new PointF(0.7f, 0.62f) });
                break;
            case "autorun":
                g.DrawEllipse(pen, 0.08f, 0.08f, 0.84f, 0.84f);
                g.DrawLines(pen, new[] { new PointF(0.5f, 0.26f), new PointF(0.5f, 0.5f), new PointF(0.68f, 0.5f) });
                g.FillEllipse(br, 0.62f, 0.62f, 0.34f, 0.34f);
                break;
            case "history":
                ArcArrow(g, pen, new RectangleF(0.1f, 0.1f, 0.8f, 0.8f), 160, -300, 0.18f);
                g.DrawLines(pen, new[] { new PointF(0.5f, 0.3f), new PointF(0.5f, 0.52f), new PointF(0.66f, 0.62f) });
                break;
            case "trash":
                g.DrawLine(pen, 0.14f, 0.24f, 0.86f, 0.24f);
                g.DrawLine(pen, 0.38f, 0.24f, 0.42f, 0.1f); g.DrawLine(pen, 0.42f, 0.1f, 0.58f, 0.1f); g.DrawLine(pen, 0.58f, 0.1f, 0.62f, 0.24f);
                g.DrawPolygon(pen, new[] { new PointF(0.24f, 0.34f), new PointF(0.76f, 0.34f), new PointF(0.7f, 0.9f), new PointF(0.3f, 0.9f) });
                break;
            case "check":
                g.DrawLines(pen, new[] { new PointF(0.16f, 0.52f), new PointF(0.4f, 0.76f), new PointF(0.84f, 0.26f) }); break;
            case "okcircle":
                g.FillEllipse(br, 0f, 0f, 1f, 1f);
                using (var wp = P(Color.White, w * 1.1f)) g.DrawLines(wp, new[] { new PointF(0.26f, 0.52f), new PointF(0.44f, 0.7f), new PointF(0.76f, 0.32f) });
                break;
            case "errcircle":
                g.FillEllipse(br, 0f, 0f, 1f, 1f);
                using (var wp = P(Color.White, w * 1.1f)) { g.DrawLine(wp, 0.32f, 0.32f, 0.68f, 0.68f); g.DrawLine(wp, 0.68f, 0.32f, 0.32f, 0.68f); }
                break;
            case "ring":
                g.DrawEllipse(pen, 0.1f, 0.1f, 0.8f, 0.8f); break;
            case "warning":
            {
                using var path = new GraphicsPath();
                path.AddPolygon(new[] { new PointF(0.5f, 0.04f), new PointF(0.98f, 0.92f), new PointF(0.02f, 0.92f) });
                g.FillPath(br, path);
                using var wp = P(Color.White, w * 1.1f);
                g.DrawLine(wp, 0.5f, 0.36f, 0.5f, 0.6f); g.FillEllipse(Brushes.White, 0.43f, 0.7f, 0.14f, 0.14f);
                break;
            }
            case "arrowright":
                using (var hp = P(c, w * 1.2f)) Arrow(g, hp, new PointF(0.1f, 0.5f), new PointF(0.88f, 0.5f), 0.32f);
                break;
            case "arrowleft":
                using (var hp = P(c, w * 1.2f)) Arrow(g, hp, new PointF(0.9f, 0.5f), new PointF(0.12f, 0.5f), 0.32f);
                break;
            case "move":
                ArcArrow(g, pen, new RectangleF(0.14f, 0.3f, 0.72f, 0.72f), 190, 150, 0.24f); break;
            case "twoway":
                Arrow(g, pen, new PointF(0.12f, 0.34f), new PointF(0.88f, 0.34f), 0.2f);
                Arrow(g, pen, new PointF(0.88f, 0.68f), new PointF(0.12f, 0.68f), 0.2f);
                break;
            case "folder":
            case "folderplus":
            case "folderminus":
            {
                using var path = new GraphicsPath();
                path.AddPolygon(new[] { new PointF(0.06f, 0.22f), new PointF(0.38f, 0.22f), new PointF(0.46f, 0.32f), new PointF(0.94f, 0.32f), new PointF(0.94f, 0.84f), new PointF(0.06f, 0.84f) });
                if (name == "folder") g.FillPath(br, path);
                else
                {
                    g.DrawPath(pen, path);
                    g.DrawLine(pen, 0.34f, 0.58f, 0.66f, 0.58f);
                    if (name == "folderplus") g.DrawLine(pen, 0.5f, 0.44f, 0.5f, 0.72f);
                }
                break;
            }
            case "funnel":
                g.FillPolygon(br, new[] { new PointF(0.06f, 0.12f), new PointF(0.94f, 0.12f), new PointF(0.6f, 0.52f), new PointF(0.6f, 0.9f), new PointF(0.4f, 0.78f), new PointF(0.4f, 0.52f) });
                break;
            case "shield":
            {
                using var path = new GraphicsPath();
                path.AddBezier(0.5f, 0.04f, 0.66f, 0.14f, 0.8f, 0.16f, 0.9f, 0.16f);
                path.AddBezier(0.9f, 0.16f, 0.9f, 0.6f, 0.76f, 0.82f, 0.5f, 0.96f);
                path.AddBezier(0.5f, 0.96f, 0.24f, 0.82f, 0.1f, 0.6f, 0.1f, 0.16f);
                path.AddBezier(0.1f, 0.16f, 0.2f, 0.16f, 0.34f, 0.14f, 0.5f, 0.04f);
                g.DrawPath(pen, path);
                g.DrawLines(pen, new[] { new PointF(0.32f, 0.5f), new PointF(0.46f, 0.64f), new PointF(0.7f, 0.38f) });
                break;
            }
            case "gauge":
                g.DrawArc(pen, 0.08f, 0.16f, 0.84f, 0.84f, 160, 220);
                using (var hp = P(c, w * 1.2f)) g.DrawLine(hp, 0.5f, 0.58f, 0.74f, 0.36f);
                g.FillEllipse(br, 0.42f, 0.5f, 0.16f, 0.16f);
                break;
            case "terminal":
            {
                using var path = Rounded(new RectangleF(0.06f, 0.14f, 0.88f, 0.72f), 0.1f);
                g.DrawPath(pen, path);
                g.DrawLines(pen, new[] { new PointF(0.24f, 0.36f), new PointF(0.4f, 0.5f), new PointF(0.24f, 0.64f) });
                g.DrawLine(pen, 0.5f, 0.66f, 0.74f, 0.66f);
                break;
            }
            case "calendar":
            {
                using var path = Rounded(new RectangleF(0.08f, 0.14f, 0.84f, 0.78f), 0.08f);
                g.DrawPath(pen, path);
                g.DrawLine(pen, 0.08f, 0.36f, 0.92f, 0.36f);
                g.DrawLine(pen, 0.3f, 0.06f, 0.3f, 0.22f); g.DrawLine(pen, 0.7f, 0.06f, 0.7f, 0.22f);
                foreach (var (x, y) in new[] { (0.28f, 0.52f), (0.5f, 0.52f), (0.72f, 0.52f), (0.28f, 0.72f), (0.5f, 0.72f) })
                    g.FillEllipse(br, x - 0.05f, y - 0.05f, 0.1f, 0.1f);
                break;
            }
            case "bolt":
                g.FillPolygon(br, new[] { new PointF(0.58f, 0.04f), new PointF(0.16f, 0.56f), new PointF(0.46f, 0.56f), new PointF(0.38f, 0.96f), new PointF(0.84f, 0.42f), new PointF(0.54f, 0.42f) });
                break;
            case "plug":
                g.DrawLine(pen, 0.36f, 0.06f, 0.36f, 0.3f); g.DrawLine(pen, 0.64f, 0.06f, 0.64f, 0.3f);
                using (var path = Rounded(new RectangleF(0.2f, 0.3f, 0.6f, 0.34f), 0.1f)) g.DrawPath(pen, path);
                g.DrawLine(pen, 0.5f, 0.64f, 0.5f, 0.94f);
                break;
            case "power":
                g.DrawArc(pen, 0.12f, 0.14f, 0.76f, 0.76f, -60, 300);
                g.DrawLine(pen, 0.5f, 0.06f, 0.5f, 0.46f);
                break;
            case "bell":
            {
                using var path = new GraphicsPath();
                path.AddBezier(0.2f, 0.74f, 0.26f, 0.6f, 0.2f, 0.2f, 0.5f, 0.16f);
                path.AddBezier(0.5f, 0.16f, 0.8f, 0.2f, 0.74f, 0.6f, 0.8f, 0.74f);
                path.CloseFigure();
                g.DrawPath(pen, path);
                g.DrawLine(pen, 0.12f, 0.76f, 0.88f, 0.76f);
                g.FillEllipse(br, 0.42f, 0.82f, 0.16f, 0.14f);
                break;
            }
            case "cloud":
            {
                using var path = new GraphicsPath();
                path.AddArc(0.06f, 0.42f, 0.36f, 0.36f, 90, 180);
                path.AddArc(0.26f, 0.2f, 0.46f, 0.46f, 200, 160);
                path.AddArc(0.6f, 0.38f, 0.36f, 0.4f, 270, 180);
                path.CloseFigure();
                g.FillPath(br, path);
                break;
            }
            case "link":
            {
                using var p1 = Rounded(new RectangleF(0.06f, 0.36f, 0.5f, 0.28f), 0.14f);
                using var p2 = Rounded(new RectangleF(0.44f, 0.36f, 0.5f, 0.28f), 0.14f);
                g.DrawPath(pen, p1); g.DrawPath(pen, p2);
                break;
            }
            case "drive":
            {
                using var path = Rounded(new RectangleF(0.04f, 0.3f, 0.92f, 0.44f), 0.1f);
                g.FillPath(br, path);
                g.FillEllipse(Brushes.White, 0.72f, 0.46f, 0.12f, 0.12f);
                g.FillRectangle(Brushes.White, 0.16f, 0.49f, 0.4f, 0.06f);
                break;
            }
            case "usb":
            {
                using var path = Rounded(new RectangleF(0.22f, 0.34f, 0.56f, 0.62f), 0.1f);
                g.FillPath(br, path);
                g.DrawRectangle(pen, 0.32f, 0.06f, 0.36f, 0.28f);
                g.FillRectangle(Brushes.White, 0.36f, 0.5f, 0.28f, 0.06f);
                break;
            }
            case "server":
            {
                using var p1 = Rounded(new RectangleF(0.1f, 0.06f, 0.8f, 0.38f), 0.08f);
                using var p2 = Rounded(new RectangleF(0.1f, 0.54f, 0.8f, 0.38f), 0.08f);
                g.FillPath(br, p1); g.FillPath(br, p2);
                g.FillEllipse(Brushes.White, 0.7f, 0.2f, 0.1f, 0.1f); g.FillEllipse(Brushes.White, 0.7f, 0.68f, 0.1f, 0.1f);
                break;
            }
            case "info":
                g.DrawEllipse(pen, 0.08f, 0.08f, 0.84f, 0.84f);
                g.DrawLine(pen, 0.5f, 0.46f, 0.5f, 0.72f); g.FillEllipse(br, 0.43f, 0.24f, 0.14f, 0.14f);
                break;
            default:
                g.FillEllipse(br, 0.2f, 0.2f, 0.6f, 0.6f); break;
        }
    }
}

/// <summary>Windows' own small icon for a file type (by extension) or a folder, cached. No file needs to exist.</summary>
static class FileIcons
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Bitmap For(string path, bool isDir)
    {
        var key = isDir ? "<dir>" : Path.GetExtension(path ?? "");
        if (key.Length > 12) key = "";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var b)) return b;
            const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;
            const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_USEFILEATTRIBUTES = 0x10;
            var info = new SHFILEINFO();
            try
            {
                SHGetFileInfo(isDir ? "folder" : "file" + key, isDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info,
                    (uint)System.Runtime.InteropServices.Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES);
                if (info.hIcon != IntPtr.Zero)
                {
                    using var ico = Icon.FromHandle(info.hIcon);
                    b = ico.ToBitmap();
                    DestroyIcon(info.hIcon);
                }
            }
            catch { }
            return Cache[key] = b;
        }
    }
}
