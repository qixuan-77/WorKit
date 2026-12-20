namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private static Color BaseColor(int index) =>
        Color.FromArgb(30 + 73 * index % 180, 45 + 47 * index % 180, 218 - 67 * index % 180);

    private static volatile bool _abort, _sendingEscape;
    private static CancellationTokenSource? _guard;
    private static Thread? _watchdog;

    private static void ReleaseCovers()
    {
        foreach (var form in Covers) form.Dispose();
        Covers.Clear();
        _guard?.Cancel();
        _watchdog?.Join();
        _watchdog = null;
        _guard?.Dispose();
        _guard = null;
    }

    // Do not depend on the test UI pumping messages to enforce the deadline.
    // Kill only this probe if its UI cannot unwind after a stop request.
    private static void GuardCovers(CancellationToken stop, int seconds, Func<bool> escape,
        Action abort, Action emergencyExit)
    {
        long deadline = Environment.TickCount64 + seconds * 1000L;
        while (!stop.IsCancellationRequested)
        {
            if (_abort || Environment.TickCount64 >= deadline || escape())
            {
                abort();
                if (!stop.WaitHandle.WaitOne(1500)) emergencyExit();
                return;
            }
            if (stop.WaitHandle.WaitOne(20)) return;
        }
    }

    private static void CoverDisplays(int seconds = 240)
    {
        Check(_guard == null && Covers.Count == 0, "Previous test backdrop still present.");
        var guard = _guard = new CancellationTokenSource();
        var stop = guard.Token;
        _watchdog = new Thread(() => GuardCovers(stop, seconds,
            () => !_sendingEscape && GetAsyncKeyState((int)Keys.Escape) < 0,
            () => _abort = true, () => Environment.Exit(3))) { IsBackground = true };
        _watchdog.Start();
        for (int i = 0; i < Screens.Length; ++i)
        {
            var r = Screens[i];
            var form = new Form
            {
                Text = "WorKit desktop test background",
                StartPosition = FormStartPosition.Manual, AutoScaleMode = AutoScaleMode.None,
                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                TopMost = true, KeyPreview = true, BackColor = BaseColor(i), Bounds = r
            };
            form.KeyDown += (_, e) => { if (!_sendingEscape && e.KeyCode == Keys.Escape) _abort = true; };
            form.MouseDown += (_, _) => _abort = true;
            form.FormClosing += (_, _) => _abort = true;
            form.Paint += (_, e) =>
            {
                e.Graphics.FillRectangle(Brushes.Gold, form.ClientSize.Width / 2, 0, 7, form.ClientSize.Height);
                e.Graphics.FillRectangle(Brushes.White, 0, form.ClientSize.Height / 2, form.ClientSize.Width, 5);
                e.Graphics.DrawString("WorKit DEMO    单击底图或按 Esc 停止测试", form.Font, Brushes.White, 12, 12);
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
        var pins = Pins();
        var index = IndexHash();
        uint before = GetClipboardSequenceNumber();
        Click(target, ToolbarButton(r, AiX, twoRows: true));
        Check(Find(Capture) == target && before == GetClipboardSequenceNumber() && Pins().SetEquals(pins),
            "AI without an installed model should leave the capture unchanged.");
        Click(target, ToolbarButton(r, CopyX, twoRows: true));
        Wait(() => Find(Capture) == 0 && GetClipboardSequenceNumber() != before,
            "Copy button did not copy and close.");
        Check(Pins().SetEquals(pins), "Copy button unexpectedly changed the pins.");
        using var image = ClipboardBitmap();
        VerifyRecording(index, "ordinary screenshot");
        Check(image.Size == r.Size &&
              image.GetPixel(75, 36).ToArgb() == Color.FromArgb(237, 60, 64).ToArgb() &&
              image.GetPixel(75, 62).ToArgb() == BaseColor(0).ToArgb(),
              "Copy output missing annotation or underlying pixels.");
        Console.WriteLine("F03 PASS ordinary copy preserved pixels, no new pin.");
        // The receiving RichEdit belongs to the probe, not the product.
        using var receiver = new RichTextBox();
        _ = receiver.Handle;
        receiver.Paste();
        string rtf = receiver.Rtf ?? "";
        if (rtf.Contains(@"\pict") || rtf.Contains(@"\object"))
            Console.WriteLine("T11 PASS Copy button, rectangle pixels and RichEdit paste in separate test process.");
        else
            Console.WriteLine("T11 PARTIAL Copy and edited bitmap verified, RichEdit image not confirmed.");

        target = BeginCapture();
        var corner = new Rectangle(Screens[0].Left + 3, Screens[0].Bottom - 190, 300, 187);
        Drag(target, corner.Location, End(corner));
        before = GetClipboardSequenceNumber();
        Click(target, ToolbarButton(corner, CancelX));
        Wait(() => Find(Capture) == 0, "Cancel button did not close capture.");
        Check(before == GetClipboardSequenceNumber() && Pins().SetEquals(pins), "Cancel had side effects.");
        target = BeginCapture();
        Drag(target, r.Location, End(r));
        using var enter = Complete(target, enter: true);
        VerifyPixels(enter, r);
        Console.WriteLine("Cancel at lower-left and Enter copy PASS, pins unchanged.");
    }

    private static void VerifyRepetition()
    {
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

    private static string Resources()
    {
        App.Refresh();
        return $"GDI={GetGuiResources(App.Handle, 0)}, USER={GetGuiResources(App.Handle, 1)}, " +
               $"handles={App.HandleCount}, privateMiB={App.PrivateMemorySize64 / 1048576}";
    }
}
