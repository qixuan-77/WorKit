using System.Drawing.Drawing2D;

namespace WorKit;

internal static class Theme
{
    public static readonly Color Ink = Color.FromArgb(26, 48, 59);
    public static readonly Color Muted = Color.FromArgb(81, 103, 114);
    public static readonly Color Accent = Color.FromArgb(0, 117, 106);
    public static readonly Color Mint = Color.FromArgb(221, 246, 239);
    public static readonly Color Surface = Color.FromArgb(243, 248, 249);
    public static readonly Color Line = Color.FromArgb(218, 229, 232);
    public static readonly Color Warning = Color.FromArgb(171, 56, 35);
    public static readonly Color Rose = Color.FromArgb(255, 235, 229);

    public static string SizeOf(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KiB",
        _ => $"{bytes / 1048576d:0.##} MiB"
    };

    public static string Summary(HistoryEntry entry)
    {
        if (entry.IsImage) return $"{entry.Width} × {entry.Height} px";
        string text = entry.Summary.ReplaceLineEndings("  ").Replace('\t', ' ').Trim();
        return text.Length != 0 ? text : "空白文本";
    }

    public static Bitmap? Thumbnail(HistoryEntry? entry)
    {
        if (entry?.Thumbnail is not { Length: > 0 } bytes) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException) { return null; }
    }

    public static void Round(Graphics g, Rectangle rect, int radius, Color fill)
    {
        using var brush = new SolidBrush(fill);
        g.FillRoundedRectangle(brush, rect, new Size(radius, radius));
    }

    public static void Icon(Graphics g, Symbol symbol, Point center, float scale, Color ink)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(center.X, center.Y);
        g.ScaleTransform(scale, scale);
        using var p = new Pen(ink, 1.8f)
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        };
        void Line(params Point[] points) => g.DrawLines(p, points);
        switch (symbol)
        {
            case Symbol.Clipboard:
                Line(new(-4,-8),new(-8,-8),new(-8,10),new(8,10),new(8,-8),new(4,-8));
                g.DrawRoundedRectangle(p, new Rectangle(-4,-10,8,5), new Size(2,2));
                Line(new(-4,0),new(4,0)); Line(new(-4,5),new(1,5)); break;
            case Symbol.Keyboard:
                g.DrawRoundedRectangle(p, new Rectangle(-11,-7,22,14), new Size(3,3));
                for (int x = -7; x <= 7; x += 5)
                {
                    Line(new(x,-3), new(x+1,-3)); Line(new(x,0), new(x+1,0));
                }
                Line(new(-4,4), new(4,4)); break;
            case Symbol.Bolt:
                Line(new(2,-10),new(-8,2),new(-1,2),new(-2,10),new(8,-2),new(1,-2),new(2,-10)); break;
            case Symbol.Text:
                Line(new(-8,-4), new(-8,-8), new(8,-8), new(8,-4));
                Line(new(0,-8),new(0,8)); Line(new(-4,8),new(4,8)); break;
            case Symbol.Image:
                g.DrawRoundedRectangle(p, new Rectangle(-9,-8,18,16),new Size(2,2));
                g.DrawEllipse(p,-5,-5,3,3);
                Line(new(-9,6),new(-4,1),new(0,5),new(5,-1),new(9,3)); break;
            case Symbol.Settings:
                Line(new(-9,-5),new(-6,-5)); Line(new(0,-5),new(9,-5));
                Line(new(6,5),new(9,5)); Line(new(-9,5),new(0,5));
                g.DrawEllipse(p,-6,-8,6,6); g.DrawEllipse(p,0,2,6,6); break;
            case Symbol.Close: Line(new(-6,-6),new(6,6)); Line(new(6,-6),new(-6,6)); break;
            case Symbol.Pause: Line(new(-4,-7),new(-4,7)); Line(new(4,-7),new(4,7)); break;
            case Symbol.Play: Line(new(-5,-8),new(7,0),new(-5,8),new(-5,-8)); break;
        }
        g.Restore(state);
    }
}

internal enum Symbol { None, Clipboard, Keyboard, Bolt, Text, Image, Settings, Close, Pause, Play }

// Keep native button focus, keyboard and accessibility semantics with a shared paint style.
internal sealed class ActionButton : Button
{
    private bool _over;
    private bool _pressed;
    [System.ComponentModel.DefaultValue(false)]
    internal bool Primary { get; set; }
    [System.ComponentModel.DefaultValue(false)]
    internal bool Danger { get; init; }
    [System.ComponentModel.DefaultValue(false)]
    internal bool Selected { get; set; }
    [System.ComponentModel.DefaultValue(Symbol.None)]
    internal Symbol Glyph { get; set; }

    public ActionButton(string text)
    {
        Text = text;
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        UseMnemonic = false;
        DoubleBuffered = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _pressed = e.Button == MouseButtons.Left;
        Invalidate();
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) { _pressed = false; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool over = _over && Enabled, down = over && _pressed;
        Color fill = !Enabled ? Theme.Surface :
            Primary ? down ? Color.FromArgb(0, 78, 70) : over ? Color.FromArgb(0, 98, 86) : Theme.Accent :
            Danger && over ? down ? Color.MistyRose : Theme.Rose :
            down ? Color.FromArgb(191, 230, 223) : Selected || over ? Theme.Mint : Theme.Surface;
        Color ink = !Enabled ? Color.FromArgb(141, 157, 164) : Primary ? Color.White :
            Danger ? Theme.Warning : Selected || over ? Theme.Accent : Theme.Ink;
        float scale = Font.GetHeight(g) / 19f;
        int Px(int v) => (int)Math.Round(v * scale);
        Theme.Round(g, ClientRectangle, Px(6), fill);
        var label = ClientRectangle;
        if (Glyph != Symbol.None)
        {
            int gap = Px(24);
            int width = Text.Length == 0 ? 0 : TextRenderer.MeasureText(g, Text, Font).Width + gap;
            int x = width == 0 ? Width / 2 : (Width - width) / 2 + Px(10);
            Theme.Icon(g, Glyph, new Point(x, Height / 2), scale * .78f, ink);
            label = Rectangle.FromLTRB(gap, 0, Width, Height);
        }
        TextRenderer.DrawText(g, Text, Font, label, ink, TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3), ink, fill);
    }
}

internal abstract class SettingsDialog : Form
{
    private readonly Font _body = new("Microsoft YaHei UI", 10);
    protected readonly Font Small = new("Microsoft YaHei UI", 9);
    protected readonly Font Bold = new("Microsoft YaHei UI", 10, FontStyle.Bold);
    protected readonly Font Heading = new("Microsoft YaHei UI", 14, FontStyle.Bold);

    protected SettingsDialog(string name, Size size)
    {
        SuspendLayout();
        Font = _body;
        Text = "WorKit · " + name;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowIcon = false;
        AutoScroll = true;
        ClientSize = size;
        BackColor = Color.White;
        ForeColor = Theme.Ink;
        DoubleBuffered = true;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var work = Screen.FromControl(this).WorkingArea;
        if (Height > work.Height || Width > work.Width)
            Bounds = new Rectangle(work.Location, new Size(Math.Min(work.Width, Width), Math.Min(work.Height, Height)));
    }

    protected static Label LabelAt(Control owner, string text, Rectangle box, Font? font = null, Color? ink = null)
    {
        var label = new Label
        {
            Text = text, Bounds = box, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
            Font = font ?? owner.Font, ForeColor = ink ?? Theme.Ink, AutoEllipsis = true
        };
        owner.Controls.Add(label);
        return label;
    }

    protected static ActionButton ButtonAt(Control owner, string text, Rectangle box,
        bool primary = false, bool danger = false, Symbol glyph = Symbol.None)
    {
        var button = new ActionButton(text) { Bounds = box, Primary = primary, Danger = danger, Glyph = glyph };
        owner.Controls.Add(button);
        return button;
    }

    protected static void Divider(Control owner, int y, int width) =>
        owner.Controls.Add(new Panel { Bounds = new Rectangle(0, y, width, 1), BackColor = Theme.Line });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _body.Dispose();
        Small.Dispose();
        Bold.Dispose();
        Heading.Dispose();
    }
}
