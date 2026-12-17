namespace WorKit;

internal static class PinGeometryTests
{
    public static void Run()
    {
        CheckHitTargets();
        CheckResize();
        CheckLimits();
        CheckMovement();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void CheckHitTargets()
    {
        foreach (int dpi in new[] { 96, 120, 144, 168, 192, 288 })
        foreach (var size in new[] { new Size(640, 360), new Size(40, 40), new Size(40, 150), new Size(320, 40) })
        {
            int w = size.Width, h = size.Height;
            PinHit At(int x, int y) => PinGeometry.Hit(size, new Point(x, y), dpi);
            Require(At(-1, 0) == PinHit.None && At(w, h) == PinHit.None, "Hit outside pin");
            Require(At(w / 2, h / 2) == PinHit.Move, "Pin center must remain draggable");
            Require(At(0, 0) == PinHit.TopLeft && At(w - 1, 0) == PinHit.TopRight &&
                At(0, h - 1) == PinHit.BottomLeft && At(w - 1, h - 1) == PinHit.BottomRight, "Pin corners");
            Require(At(0, h / 2) == PinHit.Left && At(w - 1, h / 2) == PinHit.Right &&
                At(w / 2, 0) == PinHit.Top && At(w / 2, h - 1) == PinHit.Bottom, "Pin edges");
            var button = PinGeometry.CloseButton(size, dpi);
            Require(button.Width > 0 && button.Height > 0, "Empty pin close target");
            for (int y = button.Top; y < button.Bottom; y++)
                for (int x = button.Left; x < button.Right; x++)
                    Require(At(x, y) == PinHit.Close, "Pin close target overlaps resize grip");
        }
    }

    private static void CheckResize()
    {
        var start = new Rectangle(-240, -180, 320, 180);
        Require(PinGeometry.Initial(start) == start, "Initial pin moved or scaled");
        foreach (var hit in Enum.GetValues<PinHit>())
        {
            if (hit is PinHit.None or PinHit.Close or PinHit.Move) continue;
            int x = hit.HasFlag(PinHit.Left) ? -1 : hit.HasFlag(PinHit.Right) ? 1 : 0;
            int y = hit.HasFlag(PinHit.Top) ? -1 : hit.HasFlag(PinHit.Bottom) ? 1 : 0;
            var delta = new Point(160 * x, 90 * y);
            var next = PinGeometry.Drag(start, delta, hit, start.Size);
            Require(next.Size == new Size(480, 270), $"Aspect ratio on {hit}");
            Require((x < 0 ? start.Right == next.Right : x > 0 ? start.Left == next.Left :
                start.Left + start.Right == next.Left + next.Right), $"Horizontal anchor on {hit}");
            Require((y < 0 ? start.Bottom == next.Bottom : y > 0 ? start.Top == next.Top :
                start.Top + start.Bottom == next.Top + next.Bottom), $"Vertical anchor on {hit}");
            Require(PinGeometry.Drag(next, new Point(-delta.X, -delta.Y), hit, start.Size) == start,
                $"Pin failed to return to original bounds on {hit}");
        }

        foreach (var original in new[] { new Size(311, 179), new Size(179, 311) })
        {
            var bounds = new Rectangle(Point.Empty, original);
            for (int i = 0; i < 120; i++)
            {
                bounds = PinGeometry.Drag(bounds, new Point(7, 13), PinHit.BottomRight, original);
                int error = bounds.Width * original.Height - bounds.Height * original.Width;
                Require(Math.Abs(error) <= 311 / 2, "Aspect drift after repeated resizing");
                Require(PinGeometry.ImageBounds(bounds.Size, original).Size == bounds.Size,
                    "Unexpected padding from rounding");
            }
        }
    }

    private static void CheckLimits()
    {
        foreach (var source in new[] { new Size(1, 1), new Size(2000, 1), new Size(1, 2000),
            new Size(3840, 2160), new Size(600, 800) })
        {
            var selection = new Rectangle(-400, -90, source.Width, source.Height);
            var start = PinGeometry.Initial(selection);
            var image = PinGeometry.ImageBounds(start.Size, source);
            Require(start.Location + new Size(image.Location) == selection.Location, "Initial image offset");
            if (Math.Max(source.Width, source.Height) >= 320)
                Require(image.Size == source, "Thin selection unnecessarily magnified");
            var tiny = PinGeometry.Drag(start, new Point(-50000, -50000), PinHit.BottomRight, source);
            Require(tiny.Width >= 40 && tiny.Height >= 40 && tiny.Location == start.Location, "Minimum pin size");
            var visible = PinGeometry.ImageBounds(tiny.Size, source);
            Require(visible.Width >= 1 && visible.Height >= 1, "Thin image disappeared");
            var huge = PinGeometry.Drag(start, new Point(50000, 50000), PinHit.BottomRight, source);
            Require(huge.Width <= 16384 && huge.Height <= 16384 &&
                (long)huge.Width * huge.Height <= 24 * 1024 * 1024, "Unbounded pin surface");
        }
    }

    private static void CheckMovement()
    {
        Rectangle[] screens = [new(-640, -1440, 2560, 1440), new(0, 0, 1920, 1080)];
        var start = new Rectangle(350, -800, 480, 240);
        var lower = PinGeometry.Drag(start, new Point(-100, 980), PinHit.Move, start.Size);
        Require(lower == new Rectangle(250, 180, 480, 240), "Downward physical drag");
        Require(PinGeometry.Drag(lower, new Point(100, -980), PinHit.Move, start.Size) == start,
            "Upward physical drag");
        for (int y = -42; y <= 42; y++)
        {
            var seam = new Rectangle(400, y, 40, 40);
            Require(PinGeometry.KeepVisible(seam, screens) == seam, "Small pin snapped at vertical seam");
        }
        var gap = PinGeometry.KeepVisible(new Rectangle(-580, 200, 320, 180), screens);
        Require(gap.X == -580 && gap.Bottom > 0 && gap.Top < 0, "Pin lost in desktop gap");
        var outside = PinGeometry.KeepVisible(new Rectangle(9000, 8000, 320, 180), screens);
        var patch = Rectangle.Intersect(outside, screens[1]);
        Require(patch.Width >= 40 && patch.Height >= 40 && outside.Size == new Size(320, 180),
            "Off-screen pin cannot be recovered");
    }
}
