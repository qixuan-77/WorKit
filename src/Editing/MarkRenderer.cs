using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace WorKit;

internal static class MarkRenderer
{
    internal static bool IsValid(Mark mark)
    {
        Point[] points = mark.Points;
        if (points.Length == 0) return false;
        return mark.Tool switch
        {
            Tool.Pen => true,
            Tool.Text => !string.IsNullOrWhiteSpace(mark.Text),
            Tool.Arrow => points[0] != points[^1],
            Tool.Rectangle or Tool.Ellipse or Tool.Mosaic =>
                points[0].X != points[^1].X && points[0].Y != points[^1].Y,
            _ => false
        };
    }

    private static Rectangle MosaicArea(Bitmap frame, Mark mark) =>
        Rectangle.Intersect(new Rectangle(Point.Empty, frame.Size),
            Geometry.Between(mark.Points[0], mark.Points[^1]));

    internal static void Draw(Bitmap frame, Mark mark)
    {
        if (mark.Tool == Tool.Mosaic)
        {
            Rectangle area = MosaicArea(frame, mark);
            if (area.Width > 0 && area.Height > 0)
                Pixelate(frame, area, mark.BlockSize);
            return;
        }
        using var graphics = Graphics.FromImage(frame);
        DrawVector(graphics, mark);
    }

    internal static void Preview(Graphics graphics, Bitmap frame, Mark mark)
    {
        if (mark.Tool == Tool.Mosaic)
        {
            Rectangle area = MosaicArea(frame, mark);
            if (area.Width <= 0 || area.Height <= 0) return;
            using Bitmap patch = frame.Clone(area, PixelFormat.Format32bppRgb);
            Pixelate(patch, new Rectangle(Point.Empty, patch.Size), mark.BlockSize);
            graphics.DrawImageUnscaled(patch, area.Location);
            return;
        }
        GraphicsState state = graphics.Save();
        try { DrawVector(graphics, mark); }
        finally { graphics.Restore(state); }
    }

    private static Font TextFont(Mark mark) =>
        new("Microsoft YaHei UI", Math.Max(1, mark.FontSize), FontStyle.Regular, GraphicsUnit.Pixel);

    internal static Size MeasureText(Mark mark)
    {
        using var probe = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(probe);
        using var font = TextFont(mark);
        using var format = StringFormat.GenericTypographic;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        return Size.Ceiling(graphics.MeasureString(mark.Text, font, PointF.Empty, format));
    }

    private static void DrawVector(Graphics graphics, Mark mark)
    {
        Point start = mark.Points[0], end = mark.Points[^1];
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(mark.Color);
        if (mark.Tool == Tool.Text)
        {
            using var font = TextFont(mark);
            using var format = StringFormat.GenericTypographic;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString(mark.Text, font, brush, start, format);
            return;
        }

        float width = Math.Max(1, mark.Width);
        using var pen = new Pen(mark.Color, width)
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        };
        switch (mark.Tool)
        {
            case Tool.Pen:
                if (mark.Points.Length == 1)
                    graphics.FillEllipse(brush, start.X - width / 2, start.Y - width / 2, width, width);
                else
                    graphics.DrawLines(pen, mark.Points);
                break;
            case Tool.Rectangle:
                graphics.DrawRectangle(pen, Geometry.Between(start, end));
                break;
            case Tool.Ellipse:
                graphics.DrawEllipse(pen, Geometry.Between(start, end));
                break;
            case Tool.Arrow:
                DrawArrow(graphics, pen, brush, start, end);
                break;
        }
    }

    private static void DrawArrow(Graphics graphics, Pen pen, Brush brush, Point start, Point end)
    {
        float dx = end.X - start.X, dy = end.Y - start.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        float head = Math.Min(length, Math.Max(12, pen.Width * 4.5f));
        float backX = head * dx / length, backY = head * dy / length;
        float x = end.X - backX, y = end.Y - backY;
        if (length > head)
        {
            pen.EndCap = LineCap.Flat;
            graphics.DrawLine(pen, start.X, start.Y, x + backX * 0.2f, y + backY * 0.2f);
        }
        graphics.FillPolygon(brush, new PointF[] {
            end, new(x + backY * 0.42f, y - backX * 0.42f),
            new(x - backY * 0.42f, y + backX * 0.42f)
        });
    }

    // Compute true cell averages from the current composite. Merge remainders into
    // the final full cell to avoid revealing a thin strip along the bottom or right.
    private static void Pixelate(Bitmap bitmap, Rectangle area, int blockSize)
    {
        int size = Math.Clamp(blockSize, 2, 1024);
        int columns = Math.Max(1, area.Width / size);
        int rows = Math.Max(1, area.Height / size);
        int[] line = new int[area.Width];
        var sums = new (int R, int G, int B)[columns];
        BitmapData data = bitmap.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            for (int row = 0; row < rows; row++)
            {
                int top = row * size, bottom = row == rows - 1 ? area.Height : top + size;
                Array.Clear(sums);
                for (int y = top; y < bottom; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, line, 0, line.Length);
                    for (int col = 0; col < columns; col++)
                    {
                        int left = col * size, right = col == columns - 1 ? area.Width : left + size;
                        ref var sum = ref sums[col];
                        for (int x = left; x < right; x++)
                        {
                            int pixel = line[x];
                            sum.R += (pixel >> 16) & 255;
                            sum.G += (pixel >> 8) & 255;
                            sum.B += pixel & 255;
                        }
                    }
                }
                for (int col = 0; col < columns; col++)
                {
                    int left = col * size, right = col == columns - 1 ? area.Width : left + size;
                    int count = (right - left) * (bottom - top);
                    var (red, green, blue) = sums[col];
                    int average = unchecked((int)0xff000000) | ((red / count) << 16)
                        | ((green / count) << 8) | (blue / count);
                    Array.Fill(line, average, left, right - left);
                }
                for (int y = top; y < bottom; y++)
                    Marshal.Copy(line, 0, data.Scan0 + y * data.Stride, line.Length);
            }
        }
        finally { bitmap.UnlockBits(data); }
    }
}
