namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private static Color BaseColor(int index) =>
        Color.FromArgb(30 + 73 * index % 180, 45 + 47 * index % 180, 218 - 67 * index % 180);

    private static void CoverDisplays()
    {
        for (int i = 0; i < Screens.Length; ++i)
        {
            var r = Screens[i];
            var form = new Form
            {
                Text = "WorKit desktop test background",
                StartPosition = FormStartPosition.Manual, AutoScaleMode = AutoScaleMode.None,
                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                TopMost = true, BackColor = BaseColor(i), Bounds = r
            };
            form.Paint += (_, e) =>
            {
                e.Graphics.FillRectangle(Brushes.Gold, form.ClientSize.Width / 2, 0, 7, form.ClientSize.Height);
                e.Graphics.FillRectangle(Brushes.White, 0, form.ClientSize.Height / 2, form.ClientSize.Width, 5);
            };
            Covers.Add(form);
            form.Show();
            Check(SetWindowPos(form.Handle, -1, r.X, r.Y, r.Width, r.Height, 0x40), "Cannot cover display.");
            form.Refresh();
        }
        Pause(350);
    }

    private static void VerifyDisplays()
    {
        for (int i = 0; i < Screens.Length; ++i)
        {
            var r = new Rectangle(Offset(Center(Screens[i]), -152, -92), new Size(304, 184));
            var target = BeginCapture();
            Drag(target, r.Location, End(r));
            using var image = Complete(target, doubleClick: i == 0, at: Center(r));
            VerifyPixels(image, r);
            Console.WriteLine($"T04 PASS monitor {i + 1} {r}");
            if (i == 0)
                Console.WriteLine("T12 PASS WM_LBUTTONDBLCLK copied pixels and closed capture.");
        }

        foreach (var upper in Screens)
        foreach (var lower in Screens)
        {
            if (upper.Bottom != lower.Top) continue;
            int left = Math.Max(upper.Left, lower.Left);
            int right = Math.Min(upper.Right, lower.Right);
            if (right - left < 300) continue;
            var r = new Rectangle((left + right) / 2 - 140, upper.Bottom - 100, 280, 200);
            foreach (bool reverse in new[] { false, true })
            {
                var target = BeginCapture();
                if (reverse) Drag(target, End(r), r.Location);
                else Drag(target, r.Location, End(r));
                using var image = Complete(target);
                VerifyPixels(image, r);
                Console.WriteLine($"T0{(reverse ? 6 : 5)} PASS seam y={upper.Bottom} result {r}");
            }
            return;
        }
        Console.WriteLine("T05 T06 SKIP no touching vertically stacked pair with sufficient overlap.");
    }

    private static void VerifyPixels(Bitmap image, Rectangle r)
    {
        Check(image.Size == r.Size, $"Wrong image dimensions {image.Size}, expected {r.Size}.");
        for (int y = 0; y < image.Height; ++y)
        for (int x = 0; x < image.Width; ++x)
        {
            var pixel = new Point(x + r.X, y + r.Y);
            int monitor = Array.FindIndex(Screens, screen => screen.Contains(pixel));
            Check(monitor >= 0, "Test selection includes a monitor gap.");
            var center = Center(Screens[monitor]);
            var expected = pixel.Y - center.Y is >= 0 and < 5 ? Color.White :
                pixel.X - center.X is >= 0 and < 7 ? Color.Gold : BaseColor(monitor);
            if (image.GetPixel(x, y).ToArgb() != expected.ToArgb())
                throw new InvalidOperationException($"Unexpected color at {pixel} on monitor {monitor + 1}.");
        }
    }

    private static void VerifyMoveAndResize()
    {
        var target = BeginCapture();
        var r = new Rectangle(Offset(Center(Screens[0]), -180, -120), new Size(360, 230));
        Drag(target, r.Location, End(r));
        Drag(target, Center(r), Offset(Center(r), 48, 35));
        r.Offset(48, 35);
        Drag(target, End(r), Offset(End(r), 67, 28));
        r.Width += 67;
        r.Height += 28;
        using var result = Complete(target);
        VerifyPixels(result, r);
        Console.WriteLine($"T07 PASS move + lower-right resize, final region {r}");
    }

    private static void VerifyDoneButton()
    {
        var target = BeginCapture();
        var r = new Rectangle(Offset(Center(Screens[0]), -152, -92), new Size(304, 184));
        Drag(target, r.Location, End(r));
        Press(target, Keys.R);
        Drag(target, Offset(r.Location, 28, 36), Offset(r.Location, 120, 80));
        float dpi = Math.Min(GetDpiForWindow(Covers[0].Handle) / 96f, (Screens[0].Width - 12) / 502f);
        int Px(int x) => (int)Math.Round(x * dpi);
        int left = Math.Max(Screens[0].Left + Px(5), r.Right - Px(502));
        int top = r.Bottom + Px(9);
        if (top + Px(84) > Screens[0].Bottom - Px(5)) top = r.Top - Px(9) - Px(84);
        uint before = GetClipboardSequenceNumber();
        Click(target, new Point(left + Px(477), top + Px(23)));
        Wait(() => Find(Capture) == 0 && GetClipboardSequenceNumber() != before,
            "Done button did not copy and close.");
        using var image = Clipboard.GetImage() as Bitmap;
        Check(image != null && image.Size == r.Size &&
              image.GetPixel(75, 36).ToArgb() == Color.FromArgb(237, 60, 64).ToArgb() &&
              image.GetPixel(75, 62).ToArgb() == BaseColor(0).ToArgb(),
              "Done output missing annotation or underlying pixels.");
        // The receiving RichEdit belongs to the probe, not the product.
        using var receiver = new RichTextBox();
        _ = receiver.Handle;
        receiver.Paste();
        string rtf = receiver.Rtf ?? "";
        if (rtf.Contains(@"\pict") || rtf.Contains(@"\object"))
            Console.WriteLine("T11 PASS Done button, rectangle pixels and RichEdit paste in separate test process.");
        else
            Console.WriteLine("T11 PARTIAL Done and edited bitmap verified, RichEdit image not confirmed.");
    }

    private static void VerifyRepetition()
    {
        string Resources()
        {
            App.Refresh();
            return $"GDI={GetGuiResources(App.Handle, 0)}, USER={GetGuiResources(App.Handle, 1)}, " +
                   $"handles={App.HandleCount}, privateMiB={App.PrivateMemorySize64 / 1048576}";
        }
        Console.WriteLine("T18 before: " + Resources());
        for (int i = 0; i < 10; ++i)
        {
            var target = BeginCapture();
            var r = new Rectangle(Offset(Center(Screens[i % Screens.Length]), -85, -45), new Size(170, 90));
            Drag(target, r.Location, End(r));
            Press(target, Keys.R);
            Drag(target, Offset(r.Location, 21, 25), Offset(r.Location, 136, 65));
            if (i % 2 == 0) Cancel(target);
            else
            {
                Press(target, Keys.Control | Keys.Z);
                using var result = Complete(target);
                VerifyPixels(result, r);
            }
        }
        Check(!App.HasExited && Find(Capture) == 0, "Repeated captures left a window or crashed.");
        Console.WriteLine("T18 10 selection/edit/escape or undo/copy cycles without crash or open capture. After: " + Resources());
    }
}
