using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Synqra.App;

/// <summary>Light / Dark / Match Windows theme for every Synqra window.</summary>
static class Theme
{
    public sealed record Palette(
        bool Dark,
        Color Window, Color Surface, Color Header, Color Input, Color Border,
        Color Text, Color Muted, Color Accent, Color Selection, Color SelectionText,
        Color CopyRight, Color CopyLeft, Color Delete, Color Warn, Color Neutral, Color Error, Color DoneText,
        Color OkBar, Color ErrorBar, Color WarnBar, Color InfoBar, Color LogBack, Color LogHeading);

    public static readonly Palette Light = new(false,
        Window: Color.White, Surface: Color.FromArgb(250, 250, 250), Header: Color.White, Input: Color.White, Border: Color.FromArgb(210, 214, 220),
        Text: Color.FromArgb(30, 41, 59), Muted: Color.FromArgb(100, 116, 139), Accent: Color.FromArgb(37, 99, 235), Selection: Color.FromArgb(37, 99, 235), SelectionText: Color.White,
        CopyRight: Color.FromArgb(21, 128, 61), CopyLeft: Color.FromArgb(29, 78, 216), Delete: Color.FromArgb(220, 38, 38), Warn: Color.FromArgb(194, 65, 12),
        Neutral: Color.FromArgb(71, 85, 105), Error: Color.FromArgb(185, 28, 28), DoneText: Color.FromArgb(120, 120, 120),
        OkBar: Color.FromArgb(220, 252, 231), ErrorBar: Color.FromArgb(254, 226, 226), WarnBar: Color.FromArgb(254, 243, 199), InfoBar: Color.FromArgb(241, 245, 249),
        LogBack: Color.FromArgb(250, 250, 250), LogHeading: Color.FromArgb(30, 64, 175));

    public static readonly Palette Dark = new(true,
        Window: Color.FromArgb(24, 26, 31), Surface: Color.FromArgb(30, 33, 39), Header: Color.FromArgb(36, 39, 46), Input: Color.FromArgb(40, 44, 52), Border: Color.FromArgb(64, 70, 82),
        Text: Color.FromArgb(226, 232, 240), Muted: Color.FromArgb(148, 163, 184), Accent: Color.FromArgb(96, 165, 250), Selection: Color.FromArgb(37, 99, 235), SelectionText: Color.White,
        CopyRight: Color.FromArgb(74, 222, 128), CopyLeft: Color.FromArgb(96, 165, 250), Delete: Color.FromArgb(248, 113, 113), Warn: Color.FromArgb(251, 146, 60),
        Neutral: Color.FromArgb(203, 213, 225), Error: Color.FromArgb(252, 165, 165), DoneText: Color.FromArgb(120, 128, 140),
        OkBar: Color.FromArgb(20, 61, 38), ErrorBar: Color.FromArgb(76, 25, 25), WarnBar: Color.FromArgb(77, 55, 14), InfoBar: Color.FromArgb(36, 39, 46),
        LogBack: Color.FromArgb(20, 22, 26), LogHeading: Color.FromArgb(147, 197, 253));

    /// <summary>"System", "Light" or "Dark".</summary>
    public static string Mode { get; private set; } = "System";
    public static Palette Current { get; private set; } = Light;
    public static event Action Changed;

    static bool _hooked;

    public static void Init(string mode)
    {
        Mode = Normalize(mode);
        Current = Resolve();
        if (!_hooked)
        {
            _hooked = true;
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (Mode == "System" && e.Category == UserPreferenceCategory.General) SetMode("System", force: true);
            };
        }
    }

    public static void SetMode(string mode, bool force = false)
    {
        mode = Normalize(mode);
        var next = mode == "System" ? (WindowsUsesDark() ? Dark : Light) : mode == "Dark" ? Dark : Light;
        bool changed = force || next != Current || mode != Mode;
        Mode = mode; Current = next;
        if (!changed) return;
        foreach (Form f in Application.OpenForms) Apply(f);
        Changed?.Invoke();
    }

    static string Normalize(string m) => m is "Light" or "Dark" ? m : "System";
    static Palette Resolve() => Mode == "System" ? (WindowsUsesDark() ? Dark : Light) : Mode == "Dark" ? Dark : Light;

    public static bool WindowsUsesDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    /// <summary>Call once in a form's constructor: themes it now and whenever its handle is (re)created.</summary>
    public static void Attach(Form f)
    {
        f.HandleCreated += (_, _) => { TitleBar(f); Apply(f); };
        if (f.IsHandleCreated) TitleBar(f);
        Apply(f);
    }

    public static void Apply(Form f)
    {
        var p = Current;
        f.BackColor = p.Surface;
        f.ForeColor = p.Text;
        TitleBar(f);
        foreach (Control c in f.Controls) ApplyControl(c, p);
        if (f.MainMenuStrip != null) Strip(f.MainMenuStrip, p);
        f.Invalidate(true);
    }

    static void ApplyControl(Control c, Palette p)
    {
        switch (c)
        {
            case ToolStrip ts: Strip(ts, p); break;
            case ListView lv:
                lv.BackColor = p.Window; lv.ForeColor = p.Text;
                NativeScrollbars(lv);
                OwnerDrawHeader(lv);
                break;
            case TreeView tv: tv.BackColor = p.Window; tv.ForeColor = p.Text; NativeScrollbars(tv); break;
            case RichTextBox rtb: rtb.ForeColor = p.Text; if (rtb.BackColor != p.LogBack) rtb.BackColor = p.Input; NativeScrollbars(rtb); break;
            case TextBox tb: tb.BackColor = tb.ReadOnly ? p.Surface : p.Input; tb.ForeColor = p.Text; tb.BorderStyle = p.Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D; break;
            case NumericUpDown nud: nud.BackColor = p.Input; nud.ForeColor = p.Text; nud.BorderStyle = p.Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D; break;
            case ComboBox cb: cb.BackColor = p.Input; cb.ForeColor = p.Text; cb.FlatStyle = p.Dark ? FlatStyle.Flat : FlatStyle.Standard; break;
            case Button b:
                if (p.Dark)
                {
                    b.FlatStyle = FlatStyle.Flat; b.UseVisualStyleBackColor = false;
                    b.BackColor = p.Input; b.ForeColor = p.Text; b.FlatAppearance.BorderColor = p.Border;
                }
                else { b.FlatStyle = FlatStyle.Standard; b.UseVisualStyleBackColor = true; b.ForeColor = SystemColors.ControlText; }
                break;
            case LinkLabel ll: ll.LinkColor = p.Accent; ll.ActiveLinkColor = p.Accent; ll.BackColor = Color.Transparent; break;
            case TabControl tc: OwnerDrawTabs(tc); tc.Invalidate(); break;
            case TabPage tp: tp.UseVisualStyleBackColor = false; tp.BackColor = p.Surface; tp.ForeColor = p.Text; break;
            case CheckBox or RadioButton: c.ForeColor = p.Text; c.BackColor = Color.Transparent; break;
            case Label l:
                // Muted hint labels keep a muted color.
                bool muted = l.Tag as string == "muted" || l.ForeColor == Light.Muted || l.ForeColor == Dark.Muted || l.ForeColor == SystemColors.GrayText;
                if (muted) l.Tag = "muted";
                l.ForeColor = muted ? p.Muted : p.Text;
                if (l.Tag as string != "keepback") l.BackColor = Color.Transparent;
                break;
            case SplitContainer sc: sc.BackColor = p.Border; sc.Panel1.BackColor = p.Surface; sc.Panel2.BackColor = p.Surface; break;
            case ListBox { DrawMode: not DrawMode.Normal } olb: olb.BackColor = p.Header; olb.ForeColor = p.Text; break;
            default:
                c.BackColor = p.Surface; c.ForeColor = p.Text;
                if (c is ScrollableControl { AutoScroll: true }) NativeScrollbars(c);
                break;
        }
        if (c is not ToolStrip)
            foreach (Control child in c.Controls) ApplyControl(child, p);
    }

    // ── Menus, toolbars, status bar ──

    public static void Strip(ToolStrip ts, Palette p)
    {
        ts.Renderer = new StripRenderer(p);
        ts.BackColor = p.Header;
        ts.ForeColor = p.Text;
        foreach (ToolStripItem i in ts.Items) Item(i, p);
    }

    static void Item(ToolStripItem i, Palette p)
    {
        i.ForeColor = p.Text;
        if (i is ToolStripDropDownItem dd)
        {
            dd.DropDown.BackColor = p.Header;
            dd.DropDown.Renderer = new StripRenderer(p);
            foreach (ToolStripItem c in dd.DropDownItems) Item(c, p);
        }
    }

    public static void Menu(ContextMenuStrip m) { if (m != null) Strip(m, Current); }

    sealed class StripRenderer : ToolStripProfessionalRenderer
    {
        readonly Palette _p;
        public StripRenderer(Palette p) : base(new Colors(p)) { _p = p; RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _p.Text : _p.Muted;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = _p.Text; base.OnRenderArrow(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = new Rectangle(e.ImageRectangle.X - 2, e.ImageRectangle.Y - 2, e.ImageRectangle.Width + 4, e.ImageRectangle.Height + 4);
            using var b = new SolidBrush(_p.Selection);
            e.Graphics.FillRectangle(b, r);
            TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    sealed class Colors : ProfessionalColorTable
    {
        readonly Palette p;
        public Colors(Palette pal) { p = pal; UseSystemColors = false; }
        Color Hover => p.Dark ? Color.FromArgb(55, 60, 70) : Color.FromArgb(226, 232, 240);
        public override Color ToolStripGradientBegin => p.Header;
        public override Color ToolStripGradientMiddle => p.Header;
        public override Color ToolStripGradientEnd => p.Header;
        public override Color ToolStripBorder => p.Header;
        public override Color MenuStripGradientBegin => p.Header;
        public override Color MenuStripGradientEnd => p.Header;
        public override Color StatusStripGradientBegin => p.Header;
        public override Color StatusStripGradientEnd => p.Header;
        public override Color ToolStripDropDownBackground => p.Header;
        public override Color ImageMarginGradientBegin => p.Header;
        public override Color ImageMarginGradientMiddle => p.Header;
        public override Color ImageMarginGradientEnd => p.Header;
        public override Color MenuBorder => p.Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientMiddle => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color ButtonSelectedHighlight => Hover;
        public override Color ButtonSelectedGradientBegin => Hover;
        public override Color ButtonSelectedGradientMiddle => Hover;
        public override Color ButtonSelectedGradientEnd => Hover;
        public override Color ButtonSelectedBorder => Hover;
        public override Color ButtonPressedGradientBegin => Hover;
        public override Color ButtonPressedGradientMiddle => Hover;
        public override Color ButtonPressedGradientEnd => Hover;
        public override Color ButtonPressedBorder => Hover;
        public override Color ButtonCheckedGradientBegin => Hover;
        public override Color ButtonCheckedGradientMiddle => Hover;
        public override Color ButtonCheckedGradientEnd => Hover;
        public override Color SeparatorDark => p.Border;
        public override Color SeparatorLight => p.Header;
        public override Color CheckBackground => p.Selection;
        public override Color CheckSelectedBackground => p.Selection;
        public override Color CheckPressedBackground => p.Selection;
    }

    // ── List headers and tabs (Windows draws these light unless we paint them) ──

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, Func<ListViewItem, int, Image>> RowIcons = new();

    /// <summary>Shows an icon at the start of list cells (return null for none) and makes rows tall enough for it.</summary>
    public static void SetRowIcons(ListView lv, int rowHeight, Func<ListViewItem, int, Image> provider)
    {
        RowIcons.AddOrUpdate(lv, provider);
        lv.SmallImageList = new ImageList { ImageSize = new Size(1, rowHeight) };
    }

    static void OwnerDrawHeader(ListView lv)
    {
        if (lv.Tag as string == "themed") { lv.Invalidate(); return; }
        lv.Tag = "themed";
        lv.OwnerDraw = true;
        lv.DrawColumnHeader += (_, e) =>
        {
            var p = Current;
            using (var b = new SolidBrush(p.Header)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(p.Border)) { e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1); e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4); }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (e.Header.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
            var r = Rectangle.Inflate(e.Bounds, -6, 0);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, r, p.Muted, flags);
        };
        lv.DrawItem += (_, e) => e.DrawDefault = false;
        lv.DrawSubItem += (_, e) =>
        {
            // Every row is painted here: our own selection colors (Windows paints an unfocused selection light gray,
            // unreadable in dark mode), plus optional icons per cell from RowIcons.
            var p = Current;
            bool sel = e.Item.Selected;
            var bounds = e.Bounds;
            if (e.ColumnIndex == 0 && lv.Columns.Count > 0) bounds.Width = lv.Columns[0].Width;
            var back = sel ? (lv.Focused ? p.Selection : (p.Dark ? Color.FromArgb(55, 65, 81) : Color.FromArgb(203, 213, 225))) : lv.BackColor;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, bounds);
            var textColor = sel && lv.Focused ? p.SelectionText : e.Item.ForeColor;
            var r = bounds;
            if (e.ColumnIndex == 0 && lv.CheckBoxes)
            {
                var glyph = e.Item.Checked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
                var sz = CheckBoxRenderer.GetGlyphSize(e.Graphics, glyph);
                CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(r.X + 4, r.Y + (r.Height - sz.Height) / 2), glyph);
                r.X += sz.Width + 8; r.Width -= sz.Width + 8;
            }
            else { r.X += 4; r.Width -= 4; }
            if (RowIcons.TryGetValue(lv, out var provider) && provider(e.Item, e.ColumnIndex) is Image img)
            {
                int s = Math.Min(img.Height, r.Height - 2);
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(img, new Rectangle(r.X, r.Y + (r.Height - s) / 2, s, s));
                r.X += s + 6; r.Width -= s + 6;
            }
            var align = lv.Columns[e.ColumnIndex].TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            if (align == TextFormatFlags.Right) r.Width -= 4;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, r, textColor, align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        lv.SelectedIndexChanged += (_, _) => lv.Invalidate();
        lv.GotFocus += (_, _) => lv.Invalidate();
        lv.LostFocus += (_, _) => lv.Invalidate();
    }

    // Dark scrollbars for lists, trees and text boxes (Windows 10 1809+ / 11).
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> ScrollHooked = new();

    static void NativeScrollbars(Control c)
    {
        static void Set(Control x) { try { SetWindowTheme(x.Handle, Current.Dark ? "DarkMode_Explorer" : "Explorer", null); x.Invalidate(); } catch { } }
        if (c.IsHandleCreated) Set(c);
        if (!ScrollHooked.TryGetValue(c, out _))
        {
            ScrollHooked.Add(c, null);
            c.HandleCreated += (_, _) => Set(c);
        }
    }

    static void OwnerDrawTabs(TabControl tc)
    {
        if (tc.Tag as string == "themed") return;
        tc.Tag = "themed";
        tc.DrawMode = TabDrawMode.OwnerDrawFixed;
        tc.SizeMode = TabSizeMode.Normal;
        tc.DrawItem += (_, e) =>
        {
            var p = Current;
            bool sel = e.Index == tc.SelectedIndex;
            var r = tc.GetTabRect(e.Index);
            using (var b = new SolidBrush(sel ? p.Surface : p.Header)) e.Graphics.FillRectangle(b, r);
            if (sel) using (var a = new SolidBrush(p.Accent)) e.Graphics.FillRectangle(a, r.X, r.Bottom - 2, r.Width, 2);
            TextRenderer.DrawText(e.Graphics, tc.TabPages[e.Index].Text.Replace("&&", "&"), tc.Font, r, sel ? p.Text : p.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        // Paint the empty strip area to the right of the tabs.
        tc.Paint += (_, e) => { };
    }

    /// <summary>Small sun (for "switch to light") or moon (for "switch to dark") icon for the theme button.</summary>
    public static Bitmap ThemeGlyph(bool sun, Color color)
    {
        var b = new Bitmap(20, 20);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var br = new SolidBrush(color);
        if (sun)
        {
            g.FillEllipse(br, 6, 6, 8, 8);
            using var pen = new Pen(color, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                g.DrawLine(pen, 10 + (float)Math.Cos(a) * 6.5f, 10 + (float)Math.Sin(a) * 6.5f, 10 + (float)Math.Cos(a) * 8.8f, 10 + (float)Math.Sin(a) * 8.8f);
            }
        }
        else
        {
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddEllipse(3, 3, 14, 14);
            using var cut = new System.Drawing.Drawing2D.GraphicsPath();
            cut.AddEllipse(8, 0, 13, 13);
            using var region = new Region(path);
            region.Exclude(cut);
            g.FillRegion(br, region);
        }
        return b;
    }

    // ── Title bar ──

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    static void TitleBar(Form f)
    {
        if (!f.IsHandleCreated) return;
        int on = Current.Dark ? 1 : 0;
        try { DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { }
    }
}
