using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WorKit;

internal readonly record struct Display(Rectangle Area, float Scale);

internal static class Desktop
{
    public static Display[] Displays(Rectangle desktop) => Screen.AllScreens.Select(screen =>
    {
        var area = screen.Bounds;
        var monitor = MonitorFromPoint(area.Location, 2);
        float scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96f : 1;
        area.Offset(-desktop.X, -desktop.Y);
        return new Display(area, scale);
    }).ToArray();

    public static Bitmap Freeze(Rectangle desktop)
    {
        var image = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            nint source = GetDC(0);
            if (source == 0) throw new Win32Exception();
            try
            {
                nint target = graphics.GetHdc();
                try
                {
                    // SRCCOPY | CAPTUREBLT. Both DCs use physical pixels.
                    if (!BitBlt(target, 0, 0, desktop.Width, desktop.Height,
                        source, desktop.Left, desktop.Top, 0x40CC0020))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                finally { graphics.ReleaseHdc(target); }
            }
            finally { ReleaseDC(0, source); }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    public static Display Nearest(Display[] displays, Point point) => displays.MinBy(d =>
    {
        var p = Geometry.Clamp(point, d.Area);
        return (long)(p.X - point.X) * (p.X - point.X) + (long)(p.Y - point.Y) * (p.Y - point.Y)
            + (d.Area.Contains(point) ? 0 : 1);
    });

    public static Point Endpoint(Point p, Rectangle desktop, Display[] screens)
    {
        // Only snap at an outer edge, never at a shared seam. Apply the same
        // conversion to the press and release for reverse full-screen drags.
        if (screens.Any(d => d.Area.Contains(p)))
        {
            var next = new Point(p.X+1, p.Y+1);
            bool right = !screens.Any(d => d.Area.Contains(next.X, p.Y));
            bool bottom = !screens.Any(d => d.Area.Contains(p.X, next.Y));
            if (right) p.X++;
            if (bottom) p.Y++;
        }
        return Geometry.Clamp(p, desktop);
    }

    public static Rectangle Place(Rectangle bounds, Size size, Rectangle region, int gap)
    {
        int x = region.Right - size.Width;
        int y = region.Bottom + gap;
        if (y + size.Height > bounds.Bottom)
            y = region.Top - gap - size.Height;
        if (y < bounds.Top)
        {
            y = region.Bottom - size.Height - gap;
            if (region.Right + gap + size.Width <= bounds.Right) x = region.Right + gap;
            else if (region.Left - gap - size.Width >= bounds.Left) x = region.Left - gap - size.Width;
        }
        return Geometry.Move(new Rectangle(x, y, size.Width, size.Height), Point.Empty, bounds);
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point point, int flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, int rop);
}
