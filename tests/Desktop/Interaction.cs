using System.Runtime.InteropServices;
using System.Text;

namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private static nint BeginCapture(bool tray = false)
    {
        // The covers are topmost too. Activating one while a pin is open
        // would hide the very pixels the next capture needs to include.
        Check(Pins().SetEquals(KnownPins), "Unexpected pin before capture.");
        var owner = KnownPins.Count == 0 ? Covers[0].Handle : KnownPins.First();
        Foreground(owner);
        Pause(120);
        Check(!App.HasExited && Find(Tray) != 0 && Find(Settings) == 0 && Find(Capture) == 0,
            "Test application not ready.");
        for (int i = 0; i < Screens.Length; ++i)
        {
            var r = Screens[i];
            Check(Bounds(Covers[i].Handle) == r, "Display layout changed.");
            for (int x = 1; x < 10; ++x)
            for (int y = 1; y < 10; ++y)
            {
                var window = WindowFromPoint(new Point(r.X + r.Width * x / 10, r.Y + r.Height * y / 10));
                Check(window == Covers[i].Handle || (KnownPins.Contains(window) && BelongsToApp(window)),
                    "Test cover obscured. Aborting before capture.");
            }
        }
        if (tray)
        {
            Check(TrayIcon is { } icon && BelongsToApp(icon.hwnd) && HasTrayIcon(icon.hwnd, icon.id) &&
                PostMessage(icon.hwnd, 0x800, (nint)icon.id, 0x203) &&
                PostMessage(icon.hwnd, 0x800, (nint)icon.id, 0x202), "Cannot send tray double-click.");
        }
        else Press(owner, Shortcut);
        Wait(() => IsWindowVisible(Find(Capture)), "Capture did not open.", 7500);
        nint target = Find(Capture);
        Wait(() => Bounds(target) == Virtual, "Capture does not span the physical virtual desktop.");
        if (KnownPins.Count == 0) Foreground(target);
        else
        {
            // Do not repair an activation / z-order failure in the product.
            Wait(() => GetForegroundWindow() == target &&
                KnownPins.All(pin => WindowFromPoint(Center(Bounds(pin))) == target),
                "Capture did not take focus above existing pins.");
        }
        Pause(110);
        return target;
    }

    private static void Cancel(nint hwnd)
    {
        Press(hwnd, Keys.Escape);
        Wait(() => Find(Capture) == 0, "Escape did not close capture.");
        Pause(80);
        Check(Pins().SetEquals(KnownPins), "Escape in capture changed the pins.");
    }

    private static Bitmap Complete(nint hwnd, bool doubleClick = false, Point? at = null, bool enter = false)
    {
        uint before = GetClipboardSequenceNumber();
        if (doubleClick) Click(hwnd, at ?? Center(Screens[0]), twice: true);
        else Press(hwnd, enter ? Keys.Enter : Keys.Control | Keys.C);
        Wait(() => Find(Capture) == 0 && GetClipboardSequenceNumber() != before,
            "Capture did not close and change clipboard.");
        Check(Pins().SetEquals(KnownPins), "Ordinary copy changed the pins.");
        return ClipboardBitmap();
    }

    private static Bitmap ClipboardBitmap()
    {
        Wait(Clipboard.ContainsImage, "No bitmap on clipboard.");
        using var image = Clipboard.GetImage() ?? throw new InvalidOperationException("Clipboard image missing.");
        return new Bitmap(image);
    }

    // Independent black-box coordinates for the first row on the test monitor.
    private const int OcrX = 362, CancelX = 441, PinX = 477, AiX = 513, CopyX = 549;

    private static Point ToolbarButton(Rectangle region, int x, bool twoRows = false)
    {
        var screen = Screens[0];
        int height = twoRows ? 84 : 46;
        float scale = Math.Min(GetDpiForWindow(Covers[0].Handle) / 96f,
            Math.Min(screen.Width / 586f, screen.Height / (height + 12f)));
        int Px(int v) => (int)Math.Round(v * scale);
        var safe = Rectangle.Inflate(screen, -Px(5), -Px(5));
        int left = Math.Clamp(region.Right - Px(574), safe.Left, safe.Right - Px(574));
        int top = region.Bottom + Px(9);
        if (top + Px(height) > safe.Bottom) top = region.Top - Px(9) - Px(height);
        Check(top >= safe.Top, "Test requires space above or below the selection.");
        return new Point(left + Px(x), top + Px(23));
    }

    private static void Drag(nint hwnd, Point from, Point to)
    {
        Mouse(hwnd, 0x0200, from);
        Mouse(hwnd, 0x0201, from, 1);
        for (int i = 1; i <= 8; ++i)
            Mouse(hwnd, 0x0200, new Point(from.X + (to.X - from.X) * i / 8,
                from.Y + (to.Y - from.Y) * i / 8), 1);
        Mouse(hwnd, 0x0202, to);
        Pause(120);
    }

    private static void Click(nint hwnd, Point at, bool twice = false)
    {
        Mouse(hwnd, 0x0200, at);
        Mouse(hwnd, 0x0201, at, 1);
        if (BelongsToApp(hwnd)) Mouse(hwnd, 0x0202, at);
        if (twice && BelongsToApp(hwnd))
        {
            Mouse(hwnd, 0x0203, at, 1);
            if (BelongsToApp(hwnd)) Mouse(hwnd, 0x0202, at);
        }
        Pause(120);
    }

    private static void Mouse(nint hwnd, uint msg, Point at, nuint flags = 0)
    {
        Check(BelongsToApp(hwnd), "Refusing mouse input outside test application.");
        Check(ScreenToClient(hwnd, ref at), "Unable to translate mouse coordinates.");
        int data = (at.X & 0xffff) | (at.Y << 16);
        Check(SendMessageTimeout(hwnd, msg, flags, data, 2, 5000, out _) != 0, "Mouse message failed.");
    }

    private static void Foreground(nint hwnd)
    {
        Check(BelongsToApp(hwnd) || Covers.Any(f => f.Handle == hwnd), "Invalid foreground target.");
        Wait(() =>
        {
            if (GetForegroundWindow() == hwnd) return true;
            SetForegroundWindow(hwnd);
            Pause(100);
            return GetForegroundWindow() == hwnd;
        }, "Could not focus test window.", 4000);
    }

    private static void Press(nint hwnd, Keys keys)
    {
        var codes = new List<Keys>();
        if ((keys & Keys.Control) != 0) codes.Add(Keys.ControlKey);
        if ((keys & Keys.Shift) != 0) codes.Add(Keys.ShiftKey);
        if ((keys & Keys.Alt) != 0) codes.Add(Keys.Menu);
        codes.Add(keys & Keys.KeyCode);
        Input[] batch = codes.Select(k => new Input(k, false))
            .Concat(codes.AsEnumerable().Reverse().Select(k => new Input(k, true))).ToArray();
        Check(new[] { Keys.ControlKey, Keys.ShiftKey, Keys.Menu, Keys.LWin, Keys.RWin, Keys.LButton,
            Keys.RButton, keys & Keys.KeyCode }.All(key => GetAsyncKeyState((int)key) >= 0),
            "Physical key or mouse button held. Input cancelled.");
        Check(hwnd != 0 && (BelongsToApp(hwnd) || Covers.Any(f => f.Handle == hwnd))
              && GetForegroundWindow() == hwnd, "Foreground changed. Input cancelled.");
        _sendingEscape = keys == Keys.Escape;
        try
        {
            Check(!_abort && SendInput((uint)batch.Length, batch, Marshal.SizeOf<Input>()) == batch.Length, "SendInput failed.");
            Pause(160);
        }
        finally { _sendingEscape = false; }
    }

    private static bool Available(Keys keys)
    {
        const int id = 0x497;
        Check((keys & Keys.Modifiers) == (Keys.Control | Keys.Shift), "Expected Ctrl+Shift.");
        if (!RegisterHotKey(0, id, 6, (uint)(keys & Keys.KeyCode))) return false;
        Check(UnregisterHotKey(0, id), "Temporary hotkey probe could not be released.");
        return true;
    }

    private static bool AltAvailable(Keys key)
    {
        const int id = 0x498;
        if (!RegisterHotKey(0, id, 1, (uint)key)) return false;
        Check(UnregisterHotKey(0, id), "Temporary Alt hotkey could not be released.");
        return true;
    }

    private static bool BelongsToApp(nint hwnd)
    {
        if (hwnd == 0 || App == null || App.HasExited) return false;
        GetWindowThreadProcessId(hwnd, out int pid);
        return pid == App.Id;
    }

    private static nint Find(string title)
    {
        nint result = 0;
        EnumWindows((hwnd, _) =>
        {
            if (!BelongsToApp(hwnd)) return true;
            var name = new StringBuilder(256);
            GetWindowText(hwnd, name, name.Capacity);
            if (name.ToString() != title) return true;
            result = hwnd;
            return false;
        }, 0);
        return result;
    }

    private static bool FindTrayIcon()
    {
        EnumWindows((hwnd, _) =>
        {
            if (!BelongsToApp(hwnd)) return true;
            for (uint id = 0; id <= 3; ++id)
            {
                if (!HasTrayIcon(hwnd, id)) continue;
                TrayIcon = (hwnd, id);
                return false;
            }
            return true;
        }, 0);
        return TrayIcon.HasValue;
    }

    private static bool HasTrayIcon(nint hwnd, uint id)
    {
        var info = new IconId { Size = Marshal.SizeOf<IconId>(), Owner = hwnd, Id = id };
        return Shell_NotifyIconGetRect(ref info, out var r) >= 0 && r.Right > r.Left && r.Bottom > r.Top;
    }

    private static Rectangle Bounds(nint hwnd)
    {
        Check(GetWindowRect(hwnd, out var r), "Window rectangle unavailable.");
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconId { public int Size; public nint Owner; public uint Id; public Guid Guid; }

    // x64 INPUT contains a DWORD followed by an 8-byte-aligned union.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort VirtualKey;
        [FieldOffset(12)] public uint Flags;
        public Input(Keys key, bool up) { Type = 1; VirtualKey = (ushort)key; Flags = up ? 2u : 0u; }
    }

    private delegate bool Visit(nint hwnd, nint parameter);
    [DllImport("user32")] private static extern bool EnumWindows(Visit callback, nint parameter);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder name, int size);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point at);
    [DllImport("user32")] private static extern bool ScreenToClient(nint hwnd, ref Point at);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32")] private static extern bool PostMessage(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeout(nint hwnd, uint msg, nuint wp, nint lp, uint flags, uint timeout, out nuint result);
    [DllImport("user32")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("shell32")] private static extern int Shell_NotifyIconGetRect(ref IconId identifier, out Rect rect);
    [DllImport("user32")] private static extern uint GetGuiResources(nint process, uint flags);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
}
