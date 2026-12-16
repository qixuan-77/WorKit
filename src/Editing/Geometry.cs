using System.Drawing;

namespace WorKit;

public static class Geometry
{
    // Endpoints are pixel boundaries. A drag to Right or Bottom includes the last pixel.
    public static Point Clamp(Point p, Rectangle bounds) => new(
        Math.Clamp(p.X, bounds.Left, bounds.Right),
        Math.Clamp(p.Y, bounds.Top, bounds.Bottom));

    public static Rectangle Between(Point a, Point b) => Rectangle.FromLTRB(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
        Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public static Rectangle Move(Rectangle original, Point delta, Rectangle bounds)
    {
        int width = Math.Min(original.Width, bounds.Width);
        int height = Math.Min(original.Height, bounds.Height);
        return new Rectangle(
            Math.Clamp(original.X + delta.X, bounds.Left, bounds.Right - width),
            Math.Clamp(original.Y + delta.Y, bounds.Top, bounds.Bottom - height),
            width, height);
    }
}
