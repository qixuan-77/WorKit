namespace WorKit;

internal static class LayoutTests
{
    public static void Run()
    {
        Rectangle[] screens =
        [
            new(-384, -1440, 2560, 1392), new(0, 0, 1920, 1032), new(-1072, 42, 1024, 726),
            new(0, 48, 3840, 2050), new(-320, -480, 320, 480), new(0, 0, 800, 550)
        ];
        foreach (var work in screens)
        foreach (float scale in new[] { 1, 1.25f, 1.5f, 1.75f, 2, 2.5f, 3 })
        foreach (var position in Enum.GetValues<PanelPosition>())
        {
            var panel = HistoryPanel.Placement(work, scale, position);
            bool aligned = position switch
            {
                PanelPosition.Right => panel.Right == work.Right && panel.Height == work.Height,
                PanelPosition.Left => panel.Left == work.Left && panel.Height == work.Height,
                PanelPosition.Top => panel.Top == work.Top && panel.Width == work.Width,
                PanelPosition.Bottom => panel.Bottom == work.Bottom && panel.Width == work.Width,
                PanelPosition.Center => Math.Abs((panel.Left - work.Left) - (work.Right - panel.Right)) <= 1 &&
                    Math.Abs((panel.Top - work.Top) - (work.Bottom - panel.Bottom)) <= 1,
                _ => false
            };
            if (!work.Contains(panel) || !aligned || panel.Width <= 0 || panel.Height <= 0)
                throw new InvalidOperationException($"Invalid {position} panel {panel} for {work} at {scale}x");
        }

        var normal = HistoryPanel.Placement(screens[1], 1f, PanelPosition.Right);
        if (normal.Width < 900 || normal.Width > 1200)
            throw new InvalidOperationException("Unexpected dual-column width at 100%.");
    }
}
