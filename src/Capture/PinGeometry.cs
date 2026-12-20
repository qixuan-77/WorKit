namespace WorKit;

[Flags]
internal enum PinHit
{
    None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8,
    TopLeft = Top | Left, TopRight = Top | Right,
    BottomLeft = Bottom | Left, BottomRight = Bottom | Right,
    Move = 16, Close = 32
}

internal static class PinGeometry
{
    // All bounds and mouse deltas are physical pixels. Only controls scale with DPI.
    private const int MinSide = 40;

    private static double Ratio(Size size) =>
        (double)Math.Min(size.Width, size.Height) / Math.Max(size.Width, size.Height);

    public static Rectangle Initial(Rectangle selection)
    {
        var size = DisplaySize(selection.Size, Math.Max(selection.Width, selection.Height));
        var image = ImageBounds(size, selection.Size);
        return new Rectangle(selection.Left - image.Left, selection.Top - image.Top, size.Width, size.Height);
    }

    public static Rectangle Generated(Size image, Rectangle selection, Rectangle work)
    {
        double scale = Math.Min(1, .85 * Math.Min((double)work.Width / image.Width,
            (double)work.Height / image.Height));
        var size = DisplaySize(image, Math.Max(image.Width, image.Height) * scale);
        var center = Rectangle.Intersect(selection, work);
        if (center.IsEmpty) center = work;
        var bounds = new Rectangle(center.X + (center.Width - size.Width) / 2,
            center.Y + (center.Height - size.Height) / 2, size.Width, size.Height);
        return Geometry.Move(bounds, Point.Empty, work);
    }

    private static Size DisplaySize(Size original, double length)
    {
        const int maxSide = 16384, maxArea = 24 * 1024 * 1024;
        double ratio = Ratio(original);
        // Limit the back buffer. For very thin strips, pad only the short side
        // instead of turning a one-pixel-high selection into a desktop-wide window.
        double min = Math.Min(320, MinSide / ratio);
        int max = Math.Min(maxSide, (int)Math.Sqrt((maxArea - maxSide) / ratio));
        int longer = (int)Math.Round(Math.Clamp(length, min, max));
        int shorter = Math.Max(MinSide, (int)Math.Round(longer * ratio));
        return original.Width >= original.Height ? new Size(longer, shorter) : new Size(shorter, longer);
    }

    public static Rectangle ImageBounds(Size size, Size original)
    {
        if (size.Width <= 0 || size.Height <= 0) return Rectangle.Empty;
        bool wide = original.Width >= original.Height;
        int longer = wide ? size.Width : size.Height;
        int limit = wide ? size.Height : size.Width;
        double ratio = Ratio(original);
        int shorter = Math.Max(1, (int)Math.Round(longer * ratio));
        if (shorter > limit)
        {
            shorter = limit;
            longer = Math.Max(1, (int)Math.Round(shorter / ratio));
        }
        int w = wide ? longer : shorter, h = wide ? shorter : longer;
        return new Rectangle((size.Width - w) / 2, (size.Height - h) / 2, w, h);
    }

    public static Rectangle Drag(Rectangle start, Point delta, PinHit hit, Size original)
    {
        if (hit == PinHit.Move) { start.Offset(delta); return start; }
        if (hit is PinHit.None or PinHit.Close) return start;

        // Project the gesture onto the active axis or diagonal. Always start
        // from the mouse-down rectangle and round the new size from the source.
        int x = hit.HasFlag(PinHit.Left) ? -1 : hit.HasFlag(PinHit.Right) ? 1 : 0;
        int y = hit.HasFlag(PinHit.Top) ? -1 : hit.HasFlag(PinHit.Bottom) ? 1 : 0;
        double dx = x * start.Width, dy = y * start.Height;
        double zoom = 1 + (dx * delta.X + dy * delta.Y) / (dx * dx + dy * dy);
        var size = DisplaySize(original, Math.Max(start.Width, start.Height) * zoom);
        int left = start.Left + (start.Width - size.Width) * (1 - x) / 2;
        int top = start.Top + (start.Height - size.Height) * (1 - y) / 2;
        return new Rectangle(left, top, size.Width, size.Height);
    }

    public static Rectangle KeepVisible(Rectangle bounds, ReadOnlySpan<Rectangle> screens)
    {
        // Keep a draggable patch on a real monitor, even in an L-shaped layout.
        // A small window centered on a seam must be free to straddle both screens.
        int w = Math.Min(56, bounds.Width / 2), h = Math.Min(56, bounds.Height / 2);
        var nearest = bounds;
        long best = long.MaxValue;
        foreach (var area in screens)
        {
            int x = Math.Clamp(bounds.Left, area.Left + w - bounds.Width, area.Right - w);
            int y = Math.Clamp(bounds.Top, area.Top + h - bounds.Height, area.Bottom - h);
            long dx = x - bounds.Left, dy = y - bounds.Top;
            long distance = dx * dx + dy * dy;
            if (distance == 0) return bounds;
            if (distance >= best) continue;
            nearest.Location = new Point(x, y);
            best = distance;
        }
        return nearest;
    }

    private static float Scale(Size size, int dpi) => Math.Min(dpi / 96f,
        Math.Min(Math.Min(size.Width, size.Height) / 40f, Math.Max(size.Width, size.Height) / 64f));

    public static Rectangle CloseButton(Size size, int dpi)
    {
        float scale = Scale(size, dpi);
        int side = (int)Math.Round(22 * scale);
        int inset = (int)Math.Round(8 * scale);
        return new Rectangle(size.Width - inset - side, inset, side, side);
    }

    public static PinHit Hit(Size size, Point client, int dpi)
    {
        if (!new Rectangle(Point.Empty, size).Contains(client)) return PinHit.None;
        int edge = Math.Max(1, (int)Math.Round(6 * Scale(size, dpi)));
        PinHit x = client.X < edge ? PinHit.Left : client.X >= size.Width - edge ? PinHit.Right : PinHit.None;
        PinHit y = client.Y < edge ? PinHit.Top : client.Y >= size.Height - edge ? PinHit.Bottom : PinHit.None;
        if ((x | y) != PinHit.None) return x | y;
        return CloseButton(size, dpi).Contains(client) ? PinHit.Close : PinHit.Move;
    }
}
