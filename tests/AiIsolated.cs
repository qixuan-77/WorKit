using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WorKit;

// This opt-in test creates a new noninteractive window station, not merely
// a desktop on WinSta0. A station owns its own clipboard. Never attach to an
// existing station, switch desktops, capture a screen, or send system input.
internal static partial class AiIsolated
{
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowStation(string? name, uint flags, uint access, nint attributes);
    [DllImport("user32", SetLastError = true)]
    private static extern bool SetProcessWindowStation(nint station);
    [DllImport("user32")] private static extern nint GetProcessWindowStation();
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint attributes);
    [DllImport("user32", SetLastError = true)] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(nint handle, int index, [Out] byte[] bytes, int size, out int needed);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hwnd, uint message, nint wp, string text);

    private static void ConfirmIsolation(nint station, nint desktop)
    {
        var flags = new byte[12];
        var name = new byte[512];
        if (station == 0 || desktop == 0 || GetProcessWindowStation() != station ||
            GetThreadDesktop(GetCurrentThreadId()) != desktop ||
            !GetUserObjectInformation(station, 1, flags, flags.Length, out _) ||
            (BitConverter.ToUInt32(flags, 8) & 1) != 0 ||
            !GetUserObjectInformation(station, 2, name, name.Length, out int size) || size < 4 ||
            Encoding.Unicode.GetString(name, 0, size - 2).Equals("WinSta0", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Isolation could not be proven. Refusing to access the clipboard.");
    }

    public static int Run(string profile, string fixtures)
    {
        if (!Path.IsPathFullyQualified(profile) || !Path.GetFullPath(profile).Split(Path.DirectorySeparatorChar).Contains(".work")
            || !Path.IsPathFullyQualified(fixtures)) return 2;
        // A one-shot test process owns both selected handles until process exit.
        // No reassociation with the user's station, even during shutdown.
        const uint createOnly = 1, all = 0x10000000;
        int result = 1;
        try
        {
            var station = CreateWindowStation(null, createOnly, all, 0);
            if (station == 0 && Marshal.GetLastWin32Error() == 183)
                station = CreateWindowStation("WorKitTest" + Guid.NewGuid().ToString("N"), createOnly, all, 0);
            if (station == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowStation");
            if (!SetProcessWindowStation(station)) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetProcessWindowStation");
            var desktop = CreateDesktop("WorKitDemo" + Guid.NewGuid().ToString("N"), 0, 0, 0, all, 0);
            if (desktop == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDesktop");
            var thread = new Thread(() =>
            {
                try
                {
                    if (!SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetThreadDesktop");
                    ConfirmIsolation(station, desktop);
                    Console.WriteLine("PASS newly created private window station, WSF_VISIBLE=0, separate desktop.");
                    Application.EnableVisualStyles();
                    CheckResults(profile, fixtures, () => ConfirmIsolation(station, desktop));
                    result = 0;
                }
                catch (Exception error) { Console.Error.WriteLine(error); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
        }
        catch (Exception error) { Console.Error.WriteLine(error); }
        return result;
    }

    private static void CheckResults(string profile, string fixtures, Action check)
    {
        check();
        using var owner = new Form();
        var formats = ClipboardFormats.Register();
        uint Mark(string text) => ClipboardNative.Write(formats, owner.Handle, ClipContent.FromText(text),
            ClipboardNative.GetClipboardSequenceNumber(), default);
        if (Mark("DEMO start") == 0) throw new Exception("Private clipboard not available");
        Console.WriteLine("PASS Win32 clipboard on private station.");
        using var service = new AiService(profile);
        service.Initialization.GetAwaiter().GetResult();
        if (!service.Status.Available) throw new Exception(service.Status.Message);
        using var expected = new Bitmap(Path.Combine(fixtures, "sales-result.png"));
        foreach (bool enabled in new[] { true, false })
        foreach (bool conflict in new[] { false, true })
        {
            check();
            int runs = 0, pins = 0;
            using var pin = new PinForm();
            using var form = new AiPrompt(new Bitmap(Path.Combine(fixtures, "sales.png")), new(0, 0, 640, 360),
                (image, text, token, progress) =>
                {
                    runs++;
                    return ChartGenerator.GenerateAsync(service, image, text, token, progress);
                }, () => enabled, (image, bounds) =>
                {
                    check();
                    pin.ShowPicture(image, bounds);
                    pins++;
                });
            form.Show();
            Application.DoEvents();
            var edit = form.Controls.OfType<TextBox>().Single();
            var button = form.Controls.OfType<ActionButton>().Single(b => b.Primary);
            SendMessage(edit.Handle, 0x0C, 0, "弄成柱状图");
            if (!button.Enabled) throw new Exception("Native input did not enable Generate");
            var timer = Stopwatch.StartNew();
            button.PerformClick();
            if (button.Enabled || runs != 1) throw new Exception("Submission was not accepted");
            uint stamp = conflict ? Mark("DEMO newer clipboard") : ClipboardNative.GetClipboardSequenceNumber();
            void Wait()
            {
                while (!form.IsDisposed && !button.Enabled && timer.Elapsed.TotalSeconds < 245)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                check();
            }
            Wait();
            if (conflict)
            {
                if (ClipboardNative.GetClipboardSequenceNumber() != stamp || form.IsDisposed ||
                    button.Text != "复制生成图片" || !button.Enabled) throw new Exception("Conflict recovery failed");
                button.PerformClick();
                Wait();
            }
            if (!form.IsDisposed || runs != 1 || pins != (enabled ? 1 : 0) || pin.Visible != enabled ||
                enabled && (!pin.TopMost || !Screen.FromControl(pin).WorkingArea.Contains(pin.Bounds)))
                throw new Exception("Unexpected copy/pin state: " + string.Join(" ", form.Controls.OfType<Label>().Select(l => l.Text)));
            uint current = ClipboardNative.GetClipboardSequenceNumber();
            if (current == stamp) throw new Exception("Result was not copied");
            foreach (var format in new[] { formats, formats with { Png = 0, MimePng = 0 } })
            {
                var data = ClipboardNative.Read(format, -1, current, () => true);
                if (data == null || data.Format != (format.Png == 0 ? ClipboardFormats.Dib : formats.Png))
                    throw new Exception("Missing native image format");
                using var image = data.Decode()!.DecodeImage();
                if (image.Size != expected.Size) throw new Exception("Result dimensions mismatch");
                for (int y = 0; y < expected.Height; y++)
                for (int x = 0; x < expected.Width; x++)
                    if (image.GetPixel(x, y).ToArgb() != expected.GetPixel(x, y).ToArgb())
                        throw new Exception("Result pixels mismatch");
            }
            pin.Close();
            Console.WriteLine($"PASS DEMO real model/WM_SETTEXT, pin={enabled}, conflict and manual recovery={conflict}, PNG + DIB all pixels, {timer.ElapsedMilliseconds} ms");
        }
    }
}
