using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private static nint DrawFixture(Rectangle r)
    {
        var outer = Rectangle.Inflate(r, 32, 32);
        Check(Screens[0].Contains(outer), "Test pattern does not fit.");
        nint target = BeginCapture();
        Drag(target, outer.Location, End(outer));
        // Suppress the bar and hover hints for the pixel/preview comparison.
        // Keep keyboard tools active, including the normal Save As command.
        Press(target, Keys.Tab);
        // Require EVERY pixel of the intended export to match the synthetic
        // pattern before editing. The initial selection keeps grips outside it.
        using (var original = DrawPreview(target, r)) VerifyPixels(original, r);
        Drag(target, outer.Location, r.Location);
        Drag(target, End(outer), End(r));
        Point At(int x, int y) => Offset(r.Location, x, y);
        Press(target, Keys.P);
        Mouse(target, 0x201, At(32, 55), 1);
        Mouse(target, 0x200, At(66, 35), 1);
        Mouse(target, 0x200, At(100, 55), 1);
        Mouse(target, 0x202, At(130, 35));
        Press(target, Keys.R);
        Drag(target, At(165, 28), At(258, 97));
        Press(target, Keys.E);
        Drag(target, At(380, 33), At(460, 99));
        Press(target, Keys.A);
        Drag(target, At(506, 66), At(606, 66));
        Press(target, Keys.T);
        DrawType(target, At(36, 255), "", "测试");
        DrawType(target, At(41, 267), "测试", "中文 WorKit 2026");
        Press(target, Keys.M);
        Drag(target, At(312, 136), At(360, 232));
        return target;
    }

    private static void VerifySaveAndDraw()
    {
        string directory = Path.GetDirectoryName(Executable)!;
        Check(directory.Split(Path.DirectorySeparatorChar).Contains(".work", StringComparer.OrdinalIgnoreCase),
            "PNG test requires a fresh extraction under .work.");
        string path = Path.Combine(directory, $"DrawCheck-{Guid.NewGuid():N}.png");
        var r = new Rectangle(Offset(Center(Screens[0]), -320, -180), new Size(640, 360));
        nint target = DrawFixture(r);

        // A 16x16 mosaic cell here crosses the 7px gold stripe.
        int blue = BaseColor(0).ToArgb();
        int red = Color.FromArgb(237, 60, 64).ToArgb();
        int average = Color.FromArgb((30*9 + 255*7)/16, (45*9 + 215*7)/16, 218*9/16).ToArgb();
        bool Ink(Bitmap image, int start, int end)
        {
            int count = 0;
            for (int x = start; x < end; x++)
            for (int y = 255; y < 296; y++)
                if (image.GetPixel(x, y).R > 160) ++count;
            return count > 35;
        }
        void State(Bitmap image, bool chinese, bool latin, bool mosaic)
        {
            Check(Ink(image, 36, 84) == chinese && Ink(image, 96, 225) == latin,
                $"Wrong text pixels, expected CJK={chinese}, Latin={latin}.");
            Check(image.GetPixel(313, 142).ToArgb() == (mosaic ? average : blue),
                $"Wrong composite, expected mosaic={mosaic}.");
        }
        void History(Keys key, bool chinese, bool latin, bool mosaic)
        {
            Press(target, Keys.Control | key);
            using var preview = DrawPreview(target, r);
            State(preview, chinese, latin, mosaic);
        }
        History(Keys.Z, true, true, false);
        History(Keys.Z, true, false, false);
        History(Keys.Z, false, false, false);
        History(Keys.Y, true, false, false);
        History(Keys.Y, true, true, false);
        History(Keys.Y, true, true, true);
        Console.WriteLine("T09 PASS 3 undo and 3 redo, checked each text and mosaic state.");

        using var final = DrawPreview(target, r);
        var prior = IndexHash();
        DrawSave(target, path);
        Check(IndexHash().SequenceEqual(prior), "Saving PNG changed history.");
        Check(Pins().SetEquals(KnownPins), "Saving PNG unexpectedly changed the pins.");
        using var png = new Bitmap(path);
        Check(png.RawFormat.Guid == ImageFormat.Png.Guid && png.Size == r.Size, "Unexpected PNG format or dimensions.");
        State(png, true, true, true);
        Check(png.GetPixel(66,35).ToArgb() == red && png.GetPixel(100,55).ToArgb() == red, "Missing pen stroke.");
        Check(png.GetPixel(200,28).ToArgb() == red && png.GetPixel(200,55).ToArgb() == blue, "Invalid rectangle.");
        Check(png.GetPixel(420,33).ToArgb() == red && png.GetPixel(420,60).ToArgb() == blue, "Invalid ellipse.");
        Check(png.GetPixel(545,66).ToArgb() == red && png.GetPixel(594,63).ToArgb() == red, "Missing arrow or head.");
        Console.WriteLine("T08 PASS pen, rectangle, ellipse, arrow, text and mosaic in PNG.");
        Console.WriteLine("T10 Unicode WM_CHAR input, reopened and edited, mixed glyphs exported.");
        for (int x = 0; x < png.Width; ++x)
        for (int y = 0; y < png.Height; ++y)
        {
            // Selection handles cover the border, where the original pattern
            // must remain intact. Compare all other pixels with the editor.
            bool edge = x < 16 || y < 16 || x >= r.Width-16 || y >= r.Height-16;
            int expected = !edge ? final.GetPixel(x,y).ToArgb() :
                y is >= 180 and < 185 ? Color.White.ToArgb() :
                x is >= 320 and < 327 ? Color.Gold.ToArgb() : blue;
            if (png.GetPixel(x,y).ToArgb() != expected)
                throw new InvalidOperationException($"Saved PNG differs at ({x},{y}).");
        }
        Console.WriteLine($"T13 PASS Save As dialog, decoded 640x360, checked all pixels: {path}");
        VerifyPins(r, png, directory);
    }

    private static Bitmap DrawPreview(nint hwnd, Rectangle region)
    {
        Pause(100);
        Check(BelongsToApp(hwnd) && GetForegroundWindow() == hwnd &&
              WindowFromPoint(Center(region)) == hwnd, "Unexpected window above test pattern.");
        var origin = region.Location;
        Check(ScreenToClient(hwnd, ref origin), "Missing capture origin.");
        var image = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            nint source = DrawGetDC(hwnd);
            Check(source != 0, "Missing test window DC.");
            try
            {
                nint output = graphics.GetHdc();
                try
                {
                    Check(DrawCopy(output, 0, 0, region.Width, region.Height, source,
                        origin.X, origin.Y, 0x00CC0020), "Reading test preview failed.");
                }
                finally { graphics.ReleaseHdc(output); }
            }
            finally { DrawReleaseDC(hwnd, source); }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    private static void DrawType(nint hwnd, Point position, string before, string value)
    {
        Click(hwnd, position);
        nint edit = 0;
        Wait(() => (edit = DrawFocusedEdit(hwnd)) != 0, "Text tool did not focus a native edit.");
        Check(DrawRead(edit) == before, "Existing text was not reopened.");
        if (before.Length == 0)
        {
            // Use only the active keyboard layout. Never change the user's IME
            // configuration or assume the first candidate is always the same.
            foreach (var key in new[] { Keys.C, Keys.E, Keys.S, Keys.H, Keys.I, Keys.Space })
            {
                Check(DrawFocusedEdit(hwnd) == edit, "Text focus changed during IME input.");
                Press(hwnd, key);
            }
            Pause(320);
            bool han = DrawRead(edit).Any(c => c is >= '\u4e00' and <= '\u9fff');
            Console.WriteLine(han
                ? "T10 PASS active IME committed Chinese characters from pinyin and Space."
                : "T10 PARTIAL active IME did not commit Chinese characters from pinyin.");
            Check(DrawFocusedEdit(hwnd) == edit, "IME changed editor focus.");
            Press(hwnd, Keys.Control | Keys.A);
        }
        foreach (char c in value)
            Check(BelongsToApp(edit) && DrawPost(edit, 0x102, (int)c, 1), "Failed to post Unicode character.");
        Wait(() => DrawRead(edit) == value, "Incorrect Unicode edit value.");
        Press(hwnd, Keys.Enter);
        Wait(() => !BelongsToApp(edit), "Text edit did not commit.");
    }

    private static void DrawSave(nint hwnd, string path)
    {
        Press(hwnd, Keys.Control | Keys.S);
        nint dialog = 0;
        try
        {
            Wait(() => IsWindowVisible(dialog = Find("保存截图")), "Save As dialog missing.", 8500);
            Foreground(dialog);
            nint edit = 0;
            Wait(() => (edit = DrawFocusedEdit(dialog)) != 0 &&
                DrawRead(edit).StartsWith("WorKit-", StringComparison.Ordinal), "File name edit unavailable.");
            Check(!File.Exists(path) && DrawSet(edit, 0xC, 0, path, 2, 2500, out _) != 0, "Could not set PNG path.");
            Pause(180);
            Check(BelongsToApp(edit) && DrawFocusedEdit(dialog) == edit &&
                  DrawRead(edit) == path && !File.Exists(path), "Unexpected Save As destination.");
            Press(dialog, Keys.Enter);
            Wait(() => Find(Capture) == 0 && File.Exists(path), "PNG save did not finish.", 8500);
        }
        finally
        {
            if (BelongsToApp(dialog) && Find("保存截图") == dialog) PostMessage(dialog, 0x10, 0, 0);
        }
    }

    private static nint DrawFocusedEdit(nint window)
    {
        var info = new DrawThreadInfo { Size = Marshal.SizeOf<DrawThreadInfo>() };
        var name = new StringBuilder(256);
        if (!BelongsToApp(window) || !DrawThread(GetWindowThreadProcessId(window, out _), ref info) ||
            info.Active != window || !BelongsToApp(info.Focus) || !IsWindowVisible(info.Focus))
            return 0;
        DrawClass(info.Focus, name, name.Capacity);
        return name.ToString().Contains("EDIT", StringComparison.OrdinalIgnoreCase) ? info.Focus : 0;
    }

    private static string DrawRead(nint edit)
    {
        var text = new StringBuilder(1024);
        Check(BelongsToApp(edit) && DrawGet(edit, 0xD, text.Capacity, text, 2, 1500, out _) != 0,
            "Cannot read test edit.");
        return text.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawThreadInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, Menu, Move, Caret;
        public Rect CaretRect;
    }
    [DllImport("user32", EntryPoint="GetGUIThreadInfo")] private static extern bool DrawThread(uint thread, ref DrawThreadInfo info);
    [DllImport("user32", EntryPoint="GetClassNameW", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int DrawClass(nint hwnd, StringBuilder name, int capacity);
    [DllImport("user32", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern nint DrawGet(nint hwnd, uint msg, nint wp, StringBuilder text, uint flags, uint timeout, out nuint result);
    [DllImport("user32", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern nint DrawSet(nint hwnd, uint msg, nint wp, string text, uint flags, uint timeout, out nuint result);
    [DllImport("user32", EntryPoint="PostMessageW", ExactSpelling=true)]
    private static extern bool DrawPost(nint hwnd, uint msg, nint wp, nint lp);
    [DllImport("user32", EntryPoint="GetDC")] private static extern nint DrawGetDC(nint hwnd);
    [DllImport("user32", EntryPoint="ReleaseDC")] private static extern int DrawReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32", EntryPoint="BitBlt")]
    private static extern bool DrawCopy(nint dest, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
}
