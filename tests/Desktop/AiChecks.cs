using System.Text;
using System.Text.Json;

namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private static void WriteDemoConfig()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Config)!);
        using var stream = File.Open(Config, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, new
        {
            Version = 1, Capture = "Ctrl+Shift+" + (Shortcut & Keys.KeyCode),
            History = "Alt+F2", Recording = false, MaxCount = 200, MaxMiB = 256, Position = "Right"
        });
    }

    // Optional, invasive acceptance run. Uses only the known sales fixture,
    // a separate app profile, and the normal UI of the extracted release.
    private static void VerifyAi(string folder)
    {
        using var source = new Bitmap(Path.Combine(folder, "sales.png"));
        using var reference = new Bitmap(Path.Combine(folder, "sales-result.png"));
        var r = new Rectangle(Offset(Center(Screens[0]), -320, -180), source.Size);
        Check(source.Size == new Size(640, 360) && Screens[0].Contains(r), "Unexpected DEMO image size.");
        WriteDemoConfig();
        Start();
        Pause(9000);
        nint Open()
        {
            try
            {
                CoverDisplays(12);
                var destination = new Rectangle(r.Left - Screens[0].Left, r.Top - Screens[0].Top, r.Width, r.Height);
                Covers[0].Paint += (_, e) => e.Graphics.DrawImage(source, destination,
                    0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                Covers[0].Refresh();
                var shot = BeginCapture();
                Drag(shot, r.Location, End(r));
                Click(shot, ToolbarButton(r, AiX));
                Wait(() => Find(Capture) == 0, "Capture did not close, check verified weights.", 1800);
            }
            finally { ReleaseCovers(); }
            Wait(() => Find("WorKit · AI 生图") != 0, "No AI prompt.");
            var prompt = Find("WorKit · AI 生图");
            Check(GetForegroundWindow() == prompt, "AI prompt not focused.");
            nint edit = 0;
            OcrChildren(prompt, (child, _) =>
            {
                var name = new StringBuilder(256);
                OcrClass(child, name, name.Capacity);
                if (!BelongsToApp(child) || !name.ToString().Contains("EDIT", StringComparison.OrdinalIgnoreCase))
                    return true;
                edit = child;
                return false;
            }, 0);
            const string instruction = "弄成柱状图";
            // WM_SETTEXT on a multiline edit does not raise EN_CHANGE.
            // EM_REPLACESEL follows the same edit notification path as typing.
            Check(edit != 0 && DrawSet(edit, 0xC2, 1, instruction, 2, 2500, out _) != 0 &&
                DrawRead(edit) == instruction, "AI input failed.");
            var submit = OcrControl(prompt, "生成   Ctrl+Enter", false);
            Check(submit != 0 && IsWindowEnabled(submit), "AI submit button remained disabled.");
            Press(prompt, Keys.Control | Keys.Enter);
            Wait(() => BelongsToApp(prompt) && OcrControl(prompt, "取消任务", false) != 0,
                "Submission was not accepted.", 1500);
            return prompt;
        }
        uint before = GetClipboardSequenceNumber();
        nint first = Open();
        Wait(() => Delivered(first, false), "Automatic delivery failed.", 245000);
        Check(GetClipboardSequenceNumber() != before, "Generated image not copied.");
        using (var bitmap = ClipboardBitmap()) SamePixels(bitmap, reference, "AI result");
        var pin = Pins().Single();
        Check(Screens.Any(screen => screen.Contains(Bounds(pin))), "Pin overflow.");
        Foreground(pin);
        Press(pin, Keys.Escape);
        Wait(() => Pins().Count == 0, "Generated pin not closed.");
        Console.WriteLine("PASS real capture, prompt, model, clipboard pixels, pin bounds and close.");
        nint window = Open();
        Clipboard.SetText("DEMO newer clipboard");
        uint newer = GetClipboardSequenceNumber();
        Wait(() => Delivered(window, true), "Conflict recovery missing.", 245000);
        Check(GetClipboardSequenceNumber() == newer && Clipboard.GetText() == "DEMO newer clipboard",
            "Overwrote newer clipboard data.");
        OcrClickButton(window, "复制生成图片");
        Wait(() => GetClipboardSequenceNumber() != newer, "Manual copy failed.");
        using (var bitmap = ClipboardBitmap()) SamePixels(bitmap, reference, "Recovered image");
        Check(Pins().Count == 1, "Duplicate pin during recovery.");
        Console.WriteLine("PASS protected new clipboard, manual recovery, exactly one pin, history paused.");
        Stop();
    }

    private static bool Delivered(nint prompt, bool conflict)
    {
        bool open = BelongsToApp(prompt);
        return DeliveryState(open, open && OcrControl(prompt, "取消任务", false) != 0,
            open && OcrControl(prompt, "复制生成图片", false) != 0, Pins().Count, conflict);
    }

    private static bool DeliveryState(bool open, bool running, bool manual, int pins, bool conflict)
    {
        if (open && running) return false;
        Check(pins == 1 && (conflict ? open && manual : !open),
            "AI prompt closed without a result, failed, or was cancelled.");
        return true;
    }

    // Does not open any window, sample keys, start WorKit or touch the clipboard.
    private static int CheckGuards()
    {
        Check(!DeliveryState(true, true, false, 0, false) &&
            DeliveryState(false, false, false, 1, false) &&
            DeliveryState(true, false, true, 1, true), "Unexpected delivery state.");
        foreach (bool open in new[] { true, false })
        foreach (bool conflict in new[] { true, false })
        {
            try { DeliveryState(open, false, false, 0, conflict); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidOperationException("No immediate exit on close or failed request.");
        }
        foreach (bool escape in new[] { true, false })
        {
            using var stop = new CancellationTokenSource();
            GuardCovers(stop.Token, escape ? 60 : 0, () => escape, stop.Cancel,
                () => throw new Exception("Unexpected emergency exit."));
            Check(stop.IsCancellationRequested, "Stop condition missed.");
        }
        bool emergency = false;
        GuardCovers(CancellationToken.None, 0, () => false, () => { }, () => emergency = true);
        Check(emergency, "Missed non-pumping UI.");
        Console.WriteLine("PASS simulated escape, timeout, unresponsive UI, close, failure and delivery states.");
        return 0;
    }
}
