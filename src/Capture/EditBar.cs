using System.Drawing.Drawing2D;

namespace WorKit;

// The bar lives in the overlay's device-pixel coordinate system. Each icon is
// drawn on a 24-unit grid so its geometry and hit target share the same scale.
internal sealed class EditBar
{
    public const int Undo = 7, Redo = 8, Ocr = 9, Save = 10, Cancel = 11, Pin = 12, Ai = 13, Done = 14;
    private const int ButtonWidth = 36, GroupGap = 7;
    private const int BarWidth = 6 + (Done + 1) * ButtonWidth + 3 * GroupGap + 7;
    private static readonly string[] Tips =
    [
        "移动 / 裁剪  V", "画笔  P", "矩形  R", "椭圆  E", "箭头  A", "文字  T", "马赛克  M",
        "撤销  Ctrl+Z", "重做  Ctrl+Y", "识别文字  Ctrl+O", "另存为 PNG  Ctrl+S",
        "取消 Esc", "浮窗并复制", "AI 生图", "复制图片 Ctrl+C"
    ];
    private static readonly Color[] Colors =
    [
        Color.FromArgb(237,60,64), Color.DarkOrange, Color.Gold, Color.MediumSeaGreen,
        Color.FromArgb(37,121,255), Color.MediumPurple, Color.FromArgb(22,31,41), Color.White
    ];
    private static readonly int[] Widths = [2, 4, 7, 11];
    private static readonly int[] Fonts = [16, 24, 32, 48];
    private static readonly int[] Blocks = [8, 16, 28, 48];
    private static readonly Color Accent = Color.FromArgb(0,127,113);
    private static readonly Color Ink = Color.FromArgb(31,49,62);
    private static readonly Color Mint = Color.FromArgb(215,247,238);
    private int color, width = 1, font = 1, block = 1;
    private float scale;
    private readonly List<(int Id, Rectangle Rect, string Tip)> items = [];
    public Tool Tool { get; private set; }
    public Rectangle Bounds { get; private set; }
    public int Hover { get; private set; } = -1;
    private const string InstallHint = "请先在设置中下载 AI 模型";
    private string? aiHint = InstallHint;
    public bool AiEnabled => aiHint == null;
    public string Hint => Hover == Ai && aiHint != null ? aiHint : items.FirstOrDefault(i => i.Id == Hover).Tip ?? "";

    public bool SetAi(bool available, string message)
    {
        string? next = available ? null : string.IsNullOrWhiteSpace(message) ? InstallHint : message;
        if (aiHint == next) return false;
        aiHint = next;
        return true;
    }
    private int Px(int pixels) => (int)Math.Round(pixels * scale);
    private int Parameter => Tool switch { Tool.Text => font, Tool.Mosaic => block, _ => width };
    private int[] Values => Tool switch { Tool.Text => Fonts, Tool.Mosaic => Blocks, _ => Widths };

    public Mark Create(Point[] points) =>
        new(Tool, points, Colors[color], Widths[width], Fonts[font], Blocks[block]);

    public void Choose(int id)
    {
        if (id is >= 0 and < Undo) Tool = (Tool)id;
        else if (id >= 30)
        {
            if (Tool == Tool.Text) font = id - 30;
            else if (Tool == Tool.Mosaic) block = id - 30;
            else width = id - 30;
        }
        else if (id >= 20) color = id - 20;
    }

    public void Arrange(Display display, Rectangle region)
    {
        int height = Tool == Tool.Select ? 46 : 84;
        // Fit both rows and their margins even on a narrow high-DPI display.
        scale = Math.Min(display.Scale, Math.Min(display.Area.Width / (BarWidth + 12f),
            display.Area.Height / (height + 12f)));
        items.Clear();
        Hover = -1;
        var screen = Rectangle.Inflate(display.Area, -Px(5), -Px(5));
        Bounds = Desktop.Place(screen, new Size(Px(BarWidth), Px(height)),
            Rectangle.Intersect(display.Area, region), Px(9));
        // Round endpoints, not widths, to keep adjacent hit targets flush at fractional DPI.
        Rectangle At(int x, int y, int w, int h) =>
            Rectangle.FromLTRB(Bounds.X + Px(x), Bounds.Y + Px(y), Bounds.X + Px(x + w), Bounds.Y + Px(y + h));
        for (int i = 0, x = 6; i < Tips.Length; i++, x += ButtonWidth)
        {
            if (i is Undo or Ocr or Cancel) x += GroupGap;
            items.Add((i, At(x, 6, ButtonWidth, 34), Tips[i]));
        }
        if (Tool == Tool.Select) return;
        if (Tool != Tool.Mosaic)
            for (int i = 0; i < Colors.Length; i++)
                items.Add((20 + i, At(8 + 32 * i, 47, 32, 31), "标注颜色"));
        for (int i = 0; i < Values.Length; i++)
            items.Add((30 + i, At(BarWidth - 7 - (Values.Length - i) * 45, 48, 43, 29), $"{Values[i]} 像素"));
    }

    public int Hit(Point p)
    {
        foreach (var item in items)
            if (item.Rect.Contains(p)) return item.Id;
        return -1;
    }

    public bool Track(Point p)
    {
        int old = Hover;
        Hover = Hit(p);
        return Hover != old;
    }

    private static void Round(Graphics g, Color color, Rectangle r, int radius)
    {
        using var brush = new SolidBrush(color);
        g.FillRoundedRectangle(brush, r, new Size(radius, radius));
    }

    public void Paint(Graphics g, CanvasModel canvas)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var shadow = Rectangle.Inflate(Bounds, Px(2), Px(2));
        shadow.Offset(0, Px(2));
        Round(g, Color.FromArgb(64, 14, 30, 48), shadow, Px(12));
        Round(g, Color.White, Bounds, Px(10));
        using var hair = new Pen(Color.FromArgb(219,227,230), Math.Max(1, scale));
        using var face = new Font("Microsoft YaHei UI", Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        void Label(string s, Rectangle rect, Color c)
        {
            using var ink = new SolidBrush(c);
            g.DrawString(s, face, ink, rect, format);
        }
        if (Tool != Tool.Select)
        {
            g.DrawLine(hair, Bounds.Left + Px(12), Bounds.Y + Px(44), Bounds.Right - Px(12), Bounds.Y + Px(44));
            Label(Tool == Tool.Text ? "字号" : Tool == Tool.Mosaic ? "色块大小" : "线宽",
                new Rectangle(Bounds.X + Px(284), Bounds.Y + Px(46), Px(83), Px(32)), Ink);
            if (Tool == Tool.Mosaic)
                Label("拖动框选需要遮挡的区域", new Rectangle(Bounds.X, Bounds.Y + Px(46), Px(226), Px(32)), Ink);
        }
        foreach (var (id, r, _) in items)
        {
            if (id is Undo or Ocr or Cancel)
                g.DrawLine(hair, r.Left - Px(4), r.Top + Px(7), r.Left - Px(4), r.Bottom - Px(7));
            bool active = id == (int)Tool || id == Parameter + 30;
            bool disabled = (id == Undo && !canvas.CanUndo) || (id == Redo && !canvas.CanRedo) ||
                (id == Ai && !AiEnabled);
            bool over = Hover == id && !disabled;
            if (id == Done || active || over)
                Round(g, id == Done ? (over ? Color.Teal : Accent) : active ? Mint : Color.FromArgb(236,243,246),
                    Rectangle.Inflate(r,-Px(1),0), Px(6));
            if (id >= 30)
                Label(Values[id-30].ToString(), r, active ? Accent : Ink);
            else if (id >= 20)
            {
                var circle = new Rectangle(r.Left + Px(7), r.Top + Px(6), Px(18), Px(18));
                using var fill = new SolidBrush(Colors[id-20]);
                g.FillEllipse(fill, circle);
                g.DrawEllipse(hair, circle);
                if (id-20 == color)
                {
                    using var ring = new Pen(Accent, Px(2));
                    g.DrawEllipse(ring, Rectangle.Inflate(circle,Px(3),Px(3)));
                }
            }
            else
            {
                var transform = g.Save();
                g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
                g.ScaleTransform(scale, scale);
                Icon(g, id, disabled ? Color.FromArgb(182,194,199) : id == Done ? Color.White :
                    active ? Accent : id == Cancel ? Color.FromArgb(211,68,63) : Ink);
                g.Restore(transform);
            }
        }
        g.Restore(state);
    }

    private static void Icon(Graphics g, int id, Color ink)
    {
        using var p = new Pen(ink, 1.9f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fill = new SolidBrush(ink);
        void Line(params Point[] points) => g.DrawLines(p, points);
        switch (id)
        {
            case 0:
                Line(new(-9,-5),new(5,-5),new(5,9)); Line(new(-5,-9),new(-5,5),new(9,5)); break;
            case 1:
                Line(new(-9,9),new(-7,3),new(5,-9),new(9,-5),new(-3,7),new(-9,9));
                Line(new(2,-6),new(6,-2)); break;
            case 2: g.DrawRectangle(p,-9,-7,18,14); break;
            case 3: g.DrawEllipse(p,-9,-7,18,14); break;
            case 4: Line(new(-8,8),new(8,-8),new(-1,-8)); Line(new(8,-8),new(8,1)); break;
            case 5:
                Line(new(-8,-5),new(-8,-8),new(8,-8),new(8,-5));
                Line(new(0,-8),new(0,8)); Line(new(-4,8),new(4,8)); break;
            case 6:
                for (int i = 0; i < 9; i++)
                    if (i%2 == 0) g.FillRectangle(fill, i%3*6-9,i/3*6-9,6,6);
                g.DrawRectangle(p,-9,-9,18,18); break;
            case Undo: case Redo:
                if (id == Redo) g.ScaleTransform(-1,1);
                Line(new(-3,-9),new(-9,-3),new(-3,3));
                g.DrawBezier(p,-8,-3,1,-3,9,-4,9,7); break;
            case Ocr:
                for (int i = 0; i < 4; i++) { Line(new(-9,-5),new(-9,-9),new(-5,-9)); g.RotateTransform(90); }
                Line(new(-4,-3),new(4,-3)); Line(new(0,-3),new(0,5)); break;
            case Save:
                Line(new(0,-9),new(0,3)); Line(new(-5,-2),new(0,3),new(5,-2));
                Line(new(-9,3),new(-9,8),new(9,8),new(9,3)); break;
            case Cancel: Line(new(-6,-6),new(6,6)); Line(new(-6,6),new(6,-6)); break;
            case Pin:
                g.RotateTransform(45);
                Line(new(-5,-9),new(5,-9));
                Line(new(-4,-9),new(-4,-2),new(-7,1),new(-7,3),new(7,3),new(7,1),new(4,-2),new(4,-9));
                Line(new(0,3),new(0,10)); break;
            case Ai:
                Line(new(-10,7),new(-5,-7),new(-4,-7),new(1,7));
                Line(new(-8,2),new(-1,2));
                Line(new(5,-7),new(9,-7)); Line(new(7,-7),new(7,7)); Line(new(5,7),new(9,7)); break;
            case Done:
                Line(new(-6,3),new(-9,3),new(-9,-9),new(3,-9),new(3,-6));
                g.DrawRoundedRectangle(p, new Rectangle(-4,-4,13,13), new Size(2,2)); break;
        }
    }
}
