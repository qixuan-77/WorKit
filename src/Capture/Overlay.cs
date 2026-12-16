using System.Drawing.Drawing2D;

namespace WorKit;

internal sealed partial class CaptureForm
{
    private static readonly Color LineColor = Color.FromArgb(27,221,184);

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.DrawImageUnscaled(canvas.Frame, Point.Empty);
        if (mode == Mode.Draw)
        {
            var state = g.Save();
            g.SetClip(selection, CombineMode.Intersect);
            canvas.Preview(g, bar.Create(path.ToArray()));
            g.Restore(state);
        }

        using var shade = new SolidBrush(Color.FromArgb(112,4,13,24));
        var mask = g.Save();
        if (HasSelection) g.ExcludeClip(selection);
        g.FillRectangle(shade, ClientRectangle);
        g.Restore(mask);
        if (!HasSelection)
        {
            if (mode == Mode.Idle)
                Badge(g, "拖动框选截图    ·    Esc 取消", current,
                    current.Area.Left + current.Area.Width/2 - (int)(95*current.Scale),
                    current.Area.Top + (int)(40*current.Scale));
            return;
        }

        if (hidden && mode == Mode.Idle) return;
        var screen = mode == Mode.Idle ? current : Desktop.Nearest(displays, mouse);
        int radius = Math.Max(3,(int)(3.5f * screen.Scale));
        using var outline = new Pen(LineColor, Math.Max(1, (int)screen.Scale));
        g.DrawRectangle(outline, Rectangle.Inflate(selection, 1, 1));
        if (mode == Mode.Idle && ocrPanel == null)
        {
            int[] xs = [selection.Left, selection.Left + selection.Width / 2, selection.Right];
            int[] ys = [selection.Top, selection.Top + selection.Height / 2, selection.Bottom];
            for (int i = 0; i < 9; i++)
            {
                if (i == 4) continue;
                var grip = new Rectangle(xs[i%3] - radius, ys[i/3] - radius, radius*2, radius*2);
                g.FillRectangle(Brushes.White, grip);
                g.DrawRectangle(outline, grip);
            }
        }
        var corner = Desktop.Nearest(displays, selection.Location);
        Badge(g, $"{selection.Width} × {selection.Height} px", corner, selection.X,
            selection.Top - (int)(36 * corner.Scale));
        if (BarVisible)
        {
            bar.Paint(g, canvas);
            if (bar.Hint.Length != 0 && bar.Bounds.Contains(mouse))
            {
                int y = bar.Bounds.Top - (int)(36 * current.Scale);
                if (y < current.Area.Top || (bar.Bounds.Top >= selection.Bottom &&
                    bar.Bounds.Bottom + (int)(38 * current.Scale) <= current.Area.Bottom))
                    y = bar.Bounds.Bottom + (int)(6 * current.Scale);
                Badge(g, bar.Hint, current, mouse.X - (int)(25 * current.Scale), y);
            }
        }
    }

    private static void Badge(Graphics g, string text, Display display, int x, int y)
    {
        int pad = (int)(8 * display.Scale);
        using var face = new Font("Microsoft YaHei UI", 13 * display.Scale, GraphicsUnit.Pixel);
        var size = TextRenderer.MeasureText(text, face);
        var rect = Geometry.Move(new Rectangle(x, y, size.Width + 2*pad, size.Height + pad), Point.Empty, display.Area);
        using var dark = new SolidBrush(Color.FromArgb(241,22,36,49));
        g.FillRoundedRectangle(dark, rect, new Size(pad/2, pad/2));
        TextRenderer.DrawText(g, text, face, rect, Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}
