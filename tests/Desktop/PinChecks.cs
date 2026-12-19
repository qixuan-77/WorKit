using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private static readonly HashSet<nint> KnownPins = [];

    private static HashSet<nint> Pins()
    {
        HashSet<nint> windows = [];
        EnumWindows((hwnd, _) =>
        {
            if (!BelongsToApp(hwnd)) return true;
            var title = new StringBuilder(80);
            GetWindowText(hwnd, title, title.Capacity);
            if (title.ToString() == "WorKit 浮图") windows.Add(hwnd);
            return true;
        }, 0);
        return windows;
    }

    private static void VerifyPins(Rectangle region, Bitmap expected, string directory)
    {
        Point previous = Cursor.Position;
        try
        {
            var target = DrawFixture(region);
            Press(target, Keys.Tab);
            var park = Offset(Screens[0].Location, 64, 64);
            PointAt(target, park);
            var prior = IndexHash();
            VerifyBusyClipboard(target, ToolbarButton(region, PinX, twoRows: true));
            Check(IndexHash().SequenceEqual(prior), "Failed copy changed history.");
            int count = Payloads();
            var pin = CopyAndPin(target, region, expected, twoRows: true);
            VerifyRecording(prior, "annotated pin");
            Check(Payloads() == count + 1, "Expected exactly one annotated pin payload.");
            Console.WriteLine("F04 F05 F06 PASS one pin after retry, clipboard and pin match all six annotations in PNG.");
            using (var receiver = new RichTextBox())
            {
                _ = receiver.Handle;
                receiver.Paste();
                string rtf = receiver.Rtf ?? "";
                Check(rtf.Contains(@"\pict") || rtf.Contains(@"\object"), "Pinned image did not paste.");
                Console.WriteLine("F04 PASS pasted the pinned image in the external RichEdit.");
            }
            uint before = GetClipboardSequenceNumber();
            VerifyHover(pin, region, expected, park, directory);
            VerifyPinMovement(pin, region);
            VerifyPinResize(pin, region);
            using (var rendered = DrawPreview(pin, region)) SamePixels(rendered, expected, "Restored pin");
            Check(before == GetClipboardSequenceNumber(), "Moving or resizing changed clipboard.");
            using (var image = ClipboardBitmap()) SamePixels(image, expected, "Clipboard after resizing");
            Console.WriteLine("F09 F10 F11 F19 PASS 8 resize directions, round trips, wheel, original pin and clipboard pixels.");
            VerifyPinRecapture(pin, region, expected);
            VerifyPinRepetition();
        }
        finally { Cursor.Position = previous; }
    }

    private static nint CopyAndPin(nint target, Rectangle r, Bitmap? expected = null, bool twoRows = false)
    {
        uint before = GetClipboardSequenceNumber();
        Click(target, ToolbarButton(r, PinX, twoRows));
        Wait(() => Find(Capture) == 0 && GetClipboardSequenceNumber() != before, "Pin did not copy and close.");
        var current = Pins();
        Check(current.IsSupersetOf(KnownPins) && current.Count == KnownPins.Count + 1,
            $"Pin count should increase by one, changed from {KnownPins.Count} to {current.Count}.");
        var pin = current.Except(KnownPins).Single();
        KnownPins.Add(pin);
        Check(IsWindowVisible(pin) && Bounds(pin) == r && WindowFromPoint(Center(r)) == pin,
            $"New pin hidden, obscured or misplaced, expected {r}, got {Bounds(pin)}.");
        using var image = ClipboardBitmap();
        if (expected == null) VerifyPixels(image, r);
        else SamePixels(image, expected, "Pinned clipboard");
        Foreground(pin);
        using var rendered = DrawPreview(pin, r);
        SamePixels(rendered, image, "Pin vs clipboard");
        return pin;
    }

    private static void SamePixels(Bitmap image, Bitmap expected, string operation)
    {
        Check(image.Size == expected.Size, $"{operation} size mismatch.");
        for (int y = 0; y < image.Height; ++y)
        for (int x = 0; x < image.Width; ++x)
            if (image.GetPixel(x, y).ToArgb() != expected.GetPixel(x, y).ToArgb())
                throw new InvalidOperationException($"{operation} mismatch at ({x},{y}).");
    }

    private static void VerifyBusyClipboard(nint target, Point button)
    {
        uint before = GetClipboardSequenceNumber();
        Mouse(target, 0x200, button);
        Check(BelongsToApp(target) && ScreenToClient(target, ref button), "Missing capture window.");
        int point = (button.X & 0xffff) | (button.Y << 16);
        nint dialog = 0;
        Wait(() => OpenClipboard(Covers[0].Handle), "Cannot acquire test clipboard lock.");
        try
        {
            // Post rather than synchronously waiting for the modal warning.
            Check(PostMessage(target, 0x201, 1, point) && PostMessage(target, 0x202, 0, point), "Pin click failed.");
            Wait(() => IsWindowVisible(dialog = Find("WorKit · 截图已保留")), "Missing clipboard warning.");
        }
        finally { Check(CloseClipboard(), "Cannot release clipboard lock."); }
        try
        {
            Foreground(dialog);
            Check(OcrControl(dialog, "无法复制图片。请检查剪贴板是否被占用后重试，或另存为 PNG。", false) != 0,
                "Clipboard retry warning missing.");
            Press(dialog, Keys.Enter);
            Wait(() => !BelongsToApp(dialog), "Clipboard warning did not close.");
        }
        finally { if (BelongsToApp(dialog)) PostMessage(dialog, 0x10, 0, 0); }
        Check(Find(Capture) == target && Pins().SetEquals(KnownPins) && GetClipboardSequenceNumber() == before,
            "Clipboard failure changed capture, clipboard or pins.");
        Foreground(target);
        Console.WriteLine("F20 PASS locked clipboard, retry warning, capture retained, no pin or clipboard change.");
    }

    private static void PointAt(nint window, Point at)
    {
        Check(WindowFromPoint(at) == window && (BelongsToApp(window) || Covers.Any(c => c.Handle == window)) &&
              GetAsyncKeyState((int)Keys.LButton) >= 0 && GetAsyncKeyState((int)Keys.RButton) >= 0,
              "Not safe to position pointer.");
        Cursor.Position = at;
        Pause(180);
        Check(Cursor.Position == at && WindowFromPoint(at) == window, "Pointer or window changed.");
    }

    private static Point CloseCenter(nint pin)
    {
        var r = Bounds(pin);
        int inset = (int)Math.Round(19 * GetDpiForWindow(pin) / 96f);
        return new Point(r.Right - inset, r.Top + inset);
    }

    private static void VerifyHover(nint pin, Rectangle r, Bitmap expected, Point park, string directory)
    {
        PointAt(pin, Center(r));
        using var idle = DrawPreview(pin, r);
        PointAt(pin, CloseCenter(pin));
        using var hover = DrawPreview(pin, r);
        PointAt(Covers[0].Handle, park);
        using var pure = DrawPreview(pin, r);
        SamePixels(pure, expected, "Pin after mouse leave");
        int shown = 0, highlighted = 0;
        int extent = (int)Math.Ceiling(40 * GetDpiForWindow(pin) / 96f);
        for (int y = 0; y < r.Height; y++)
        for (int x = 0; x < r.Width; x++)
        {
            int normal = idle.GetPixel(x, y).ToArgb();
            bool appeared = normal != pure.GetPixel(x, y).ToArgb();
            bool changed = normal != hover.GetPixel(x, y).ToArgb();
            if (appeared || changed) Check(x >= r.Width - extent && y < extent, "Hover changed unrelated pixels.");
            if (appeared) ++shown;
            if (changed) ++highlighted;
        }
        Check(shown > 20 && highlighted > 20, "Close button missing or not highlighted.");
        // Only save the test application's own verified synthetic fixture.
        string id = Guid.NewGuid().ToString("N");
        pure.Save(Path.Combine(directory, $"Pin-{id}.png"), ImageFormat.Png);
        hover.Save(Path.Combine(directory, $"PinHover-{id}.png"), ImageFormat.Png);
        Console.WriteLine($"F12 PASS close affordance appears, highlights and hides. Fixture id {id}.");
    }

    private static void VerifyPinMovement(nint pin, Rectangle r)
    {
        void Move(Point to)
        {
            var center = Center(Bounds(pin));
            Drag(pin, Offset(center, -27, 16), Offset(to, -27, 16));
            Check(Center(Bounds(pin)) == to && Bounds(pin).Size == r.Size,
                $"Expected center {to} and size {r.Size}, got {Bounds(pin)}.");
        }
        Move(Offset(Center(r), 55, 34));
        Move(Center(r));
        Console.WriteLine("F07 PASS off-center drag and return.");
        var upper = Screens[0];
        var lower = Screens.FirstOrDefault(s => s.Top == upper.Bottom &&
            Math.Min(s.Right, upper.Right) - Math.Max(s.Left, upper.Left) >= r.Width);
        if (lower.IsEmpty)
        {
            Console.WriteLine("F08 SKIP no touching vertical pair wide enough.");
            return;
        }
        Move(new Point((Math.Max(upper.Left, lower.Left) + Math.Min(upper.Right, lower.Right)) / 2, upper.Bottom));
        Move(Center(lower));
        uint dpi = GetDpiForWindow(pin);
        Move(Center(r));
        Console.WriteLine($"F08 PASS straddled seam, down and up, upper DPI {GetDpiForWindow(pin)}, lower DPI {dpi}.");
    }

    private static void VerifyPinResize(nint pin, Rectangle r)
    {
        for (int x = -1; x <= 1; ++x)
        for (int y = -1; y <= 1; ++y)
        {
            if (x == 0 && y == 0) continue;
            var start = Offset(Center(r), x * (r.Width / 2 - 2), y * (r.Height / 2 - 2));
            var end = Offset(start, -64 * x, -36 * y);
            Drag(pin, start, end);
            var small = new Rectangle(r.X + 32 * (1 - x), r.Y + 18 * (1 - y), r.Width - 64, r.Height - 36);
            Check(Bounds(pin) == small, $"Resize {x},{y} expected {small}, got {Bounds(pin)}.");
            if (x == -1 && y == -1)
            {
                using var scaled = DrawPreview(pin, small);
                Check(scaled.GetPixel(150, 164).ToArgb() == Color.White.ToArgb() &&
                    scaled.GetPixel(291, 92).ToArgb() == Color.Gold.ToArgb(), "Pin did not redraw at reduced size.");
                using var image = ClipboardBitmap();
                Check(image.Size == r.Size, "Resized pin replaced original clipboard dimensions.");
            }
            Drag(pin, end, start);
            Check(Bounds(pin) == r, $"Resize {x},{y} did not restore original size and position.");
        }
        var center = Center(r);
        Check(BelongsToApp(pin) && SendMessageTimeout(pin, 0x20A, 120 << 16,
            (center.X & 0xffff) | (center.Y << 16), 2, 2000, out _) != 0 && Bounds(pin) == r, "Wheel resized pin.");
    }

    private static void ClosePin(nint pin, bool button)
    {
        Foreground(pin);
        if (button) Click(pin, CloseCenter(pin));
        else Press(pin, Keys.Escape);
        Wait(() => !BelongsToApp(pin), "Pin did not close.");
        Check(KnownPins.Remove(pin) && Pins().SetEquals(KnownPins) && Find(Tray) != 0,
            "Closing pin affected other pins or tray.");
    }

    private static void VerifyPinRecapture(nint first, Rectangle r, Bitmap original)
    {
        var target = BeginCapture(tray: TrayIcon.HasValue);
        Check(WindowFromPoint(Center(r)) == target, "Capture not above pin.");
        Cancel(target);
        Check(Bounds(first) == r, "Cancel moved the first pin.");
        if (TrayIcon.HasValue) Console.WriteLine("Tray double-click callback over a pin, then Escape PASS.");

        nint Recapture(int margin)
        {
            var crop = Rectangle.Inflate(r, -margin, -margin);
            if (margin == 16) PointAt(first, Center(r)); // Show the temporary close button before capture.
            var hwnd = BeginCapture();
            PointAt(hwnd, Offset(Screens[0].Location, 64, 64));
            Check(WindowFromPoint(crop.Location) == hwnd && WindowFromPoint(End(crop)) == hwnd,
                "Original pin intercepts selection.");
            Drag(hwnd, crop.Location, End(crop));
            using var expected = original.Clone(new Rectangle(margin, margin, crop.Width, crop.Height),
                PixelFormat.Format24bppRgb);
            var result = CopyAndPin(hwnd, crop, expected);
            Check(Bounds(first) == r, "Selection moved the first pin.");
            return result;
        }
        var second = Recapture(16);
        var third = Recapture(24);
        Check(KnownPins.Count == 3 && Bounds(second) == Rectangle.Inflate(r, -16, -16), "Second pin changed.");
        Console.WriteLine("F15 F16 F17 PASS three overlapping pins, overlay hit tests, recaptured annotated pixels.");

        const string sentinel = "WorKit clipboard test";
        // Exercise another process's native edit control, avoiding the OLE
        // SetDataObject/Flush race when the clipboard is momentarily busy.
        using var editor = new TextBox { Text = sentinel };
        _ = editor.Handle;
        editor.SelectAll();
        uint previous = GetClipboardSequenceNumber();
        Wait(() =>
        {
            editor.Copy();
            return GetClipboardSequenceNumber() != previous;
        }, "The external text editor could not copy.");
        Wait(() => Clipboard.GetText() == sentinel, "Test text missing before pin operations.");
        uint sequence = GetClipboardSequenceNumber();
        Foreground(first);
        Check(WindowFromPoint(Center(r)) == first, "Activated pin not in front.");
        Drag(first, Center(r), Offset(Center(r), 33, 27));
        var corner = Offset(End(Bounds(first)), -2, -2);
        Drag(first, corner, Offset(corner, -64, -36));
        Check(Bounds(first) == new Rectangle(Offset(r.Location, 33, 27), new Size(576, 324)), "Pin not independent.");
        ClosePin(third, button: true);
        Foreground(Covers[0].Handle);
        Press(Covers[0].Handle, Keys.Escape);
        Check(Pins().SetEquals(KnownPins), "Escape outside WorKit closed a pin.");
        ClosePin(second, button: false);
        ClosePin(first, button: false);
        Check(sequence == GetClipboardSequenceNumber() && Clipboard.GetText() == sentinel,
            "Pin action replaced text on clipboard.");
        Console.WriteLine("F13 F14 F18 PASS close button, local Escape, external Escape, text clipboard retained.");
    }

    private static void VerifyPinRepetition()
    {
        var r = new Rectangle(Offset(Center(Screens[0]), -160, -90), new Size(320, 180));
        nint Create()
        {
            var target = BeginCapture();
            Drag(target, r.Location, End(r));
            return CopyAndPin(target, r);
        }

        uint gdi = GetGuiResources(App.Handle, 0), user = GetGuiResources(App.Handle, 1);
        Console.WriteLine("F21 before: " + Resources());
        for (int i = 0; i < 10; ++i)
        {
            var pin = Create();
            uint sequence = GetClipboardSequenceNumber();
            var start = Offset(End(r), -2, -2);
            Drag(pin, start, Offset(start, 64, 36));
            Check(Bounds(pin).Size == new Size(384, 216), "Repeated resize failed.");
            ClosePin(pin, button: i % 2 == 0);
            Check(sequence == GetClipboardSequenceNumber(), "Closing a pin changed clipboard.");
            using var result = ClipboardBitmap();
            VerifyPixels(result, r);
            if (i == 4 || i == 9) Console.WriteLine($"F21 after {i + 1} pin cycles, no open pins: " + Resources());
        }
        Check(GetGuiResources(App.Handle, 0) <= gdi + 2 && GetGuiResources(App.Handle, 1) <= user + 2,
            "GDI or USER objects accumulated during pin cycles.");
        for (int i = 0; i < 3; ++i) Create();
    }

    private static void VerifyTrayExit()
    {
        if (TrayIcon is not { } icon)
        {
            Console.WriteLine("F22 PARTIAL Shell icon unavailable, testing normal shutdown via WM_CLOSE only.");
            return;
        }
        Foreground(KnownPins.First());
        // WinForms NotifyIcon callback (WM_USER + 1024). Trigger the real
        // context menu on the test process without clicking in Explorer.
        Check(BelongsToApp(icon.hwnd) && HasTrayIcon(icon.hwnd, icon.id) &&
            PostMessage(icon.hwnd, 0x800, (nint)icon.id, 0x205), "Cannot open test tray menu.");
        nint menu = 0;
        Wait(() =>
        {
            EnumWindows((hwnd, _) =>
            {
                if (BelongsToApp(hwnd) && IsWindowVisible(hwnd) && !KnownPins.Contains(hwnd))
                    menu = hwnd;
                return menu == 0;
            }, 0);
            return menu != 0;
        }, "Tray menu did not appear.");
        Pause(200);
        var r = Bounds(menu);
        var exit = new Point(Center(r).X, r.Bottom - r.Height / 10);
        Check(WindowFromPoint(exit) == menu && BelongsToApp(menu), "Tray exit target obscured.");
        Click(menu, exit);
        Check(App.WaitForExit(8000) && !KnownPins.Any(IsWindowVisible), "Exit left pins or running process.");
        Console.WriteLine("F22 PASS NotifyIcon context menu exit with three pins, all windows gone.");
    }

    [DllImport("user32")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32")] private static extern bool CloseClipboard();
}
