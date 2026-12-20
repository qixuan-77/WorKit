using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WorKit;

// A separate, never activated desktop for a startup check and real WinForms
// lifecycle. Desktops share their station's clipboard: inject memory callbacks
// throughout, turn off recording in the app, and never invoke screen capture.
internal static partial class AiIsolated
{
    public static int RunDesktop(string profile, string fixtures)
    {
        if (!Path.GetFullPath(profile).Split(Path.DirectorySeparatorChar).Contains(".work") ||
            !AppContext.BaseDirectory.Split(Path.DirectorySeparatorChar).Contains(".work")) return 2;
        string name = "WorKitDemo" + Guid.NewGuid().ToString("N");
        // All WinForms threads, including the system events thread, need the
        // same desktop. A single STA reassigned after process startup could
        // stall in DestroyWindow on an inactive desktop.
        var desktop = CreateDesktop(name, 0, 0, 0, 0x10000000, 0);
        if (desktop == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDesktop");
        string folder = AppContext.BaseDirectory;
        Environment.SetEnvironmentVariable("WORKIT_TEST_MODEL", Path.GetFullPath(profile));
        Environment.SetEnvironmentVariable("WORKIT_TEST_SAMPLES", Path.GetFullPath(fixtures));
        var startup = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = name };
        var args = new StringBuilder($"WorKit.Tests.exe --ai-desktop-worker {name}");
        if (!StartWorker(Path.Combine(folder, "WorKit.Tests.exe"), args, 0, 0, false, 0x08000000, 0, folder,
            ref startup, out var info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            using var worker = Process.GetProcessById(info.Id);
            if (!worker.WaitForExit(240000))
            {
                worker.Kill();
                worker.WaitForExit(5000);
                Console.WriteLine("Hidden desktop deadline exceeded");
            }
            var log = Path.Combine(folder, name + ".log");
            if (File.Exists(log)) Console.WriteLine(File.ReadAllText(log));
            return GetExitCodeProcess(info.Process, out int code) ? code : 1;
        }
        finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
    }

    [DllImport("kernel32", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartWorker(string app, StringBuilder command, nint processAttr, nint threadAttr,
        bool inherit, int flags, nint env, string folder, ref Startup startup, out CreatedProcess process);

    public static int Worker(string name)
    {
        string? profile = Environment.GetEnvironmentVariable("WORKIT_TEST_MODEL");
        string? fixtures = Environment.GetEnvironmentVariable("WORKIT_TEST_SAMPLES");
        var bytes = new byte[512];
        if (profile == null || fixtures == null || !name.StartsWith("WorKitDemo", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[10..], "N", out _) ||
            !GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, bytes, bytes.Length, out int size)
            || size <= 2 || Encoding.Unicode.GetString(bytes, 0, size - 2) != name)
            return 3;
        using var log = new StreamWriter(File.Open(Path.Combine(AppContext.BaseDirectory, name + ".log"),
            FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        Console.SetOut(log);
        Console.WriteLine("PASS new hidden Windows desktop confirmed. No SwitchDesktop or system input.");
        try
        {
            Smoke(name);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Exception? failure = null;
            using var host = new Form { Text = "WorKit DEMO", ShowInTaskbar = false };
            host.Shown += async (_, _) =>
            {
                try { await RunFormsAsync(profile, fixtures, Path.Combine(AppContext.BaseDirectory, name)); }
                catch (Exception error) { failure = error; }
                finally { host.Close(); }
            };
            Application.Run(host);
            if (failure != null) throw failure;
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }

    private static async Task RunFormsAsync(string profile, string fixtures, string output)
    {
        Directory.CreateDirectory(output);
        void Save(Form form, string stem)
        {
            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine(output, stem + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        using var service = new AiService(profile);
        await service.Initialization;
        if (!service.Status.Available || service.Loaded) throw new Exception(service.Status.Message);
        using (var controller = new ClipboardController(output, output, new HotkeyRegistration(new ShellTests.FakeHotkeys()),
            _ => throw new Exception("DEMO settings error")))
        using (var settings = new ShortcutForm(controller, service))
        {
            settings.Show();
            settings.SelectPage(3);
            await Task.Delay(100);
            Save(settings, "ready");
            settings.Close();
        }
        var selection = new Rectangle(113, 85, 640, 360);
        using var reference = new Bitmap(Path.Combine(fixtures, "sales.png"));
        using var expected = new Bitmap(Path.Combine(fixtures, "sales-result.png"));
        Bitmap Crop()
        {
            // The DEMO frame and canvas are both disposed before inference.
            using var frame = new Bitmap(960, 540);
            using (var g = Graphics.FromImage(frame))
            {
                g.Clear(Color.Magenta);
                // The PNG's physical DPI may differ from this desktop.
                g.DrawImage(reference, selection, 0, 0, reference.Width, reference.Height, GraphicsUnit.Pixel);
            }
            using var canvas = new CanvasModel(frame);
            canvas.Commit(new Mark(Tool.Text, [new(2, 4)], Color.Black, 3, 20, 16, "DEMO outside 983761"));
            canvas.Commit(new Mark(Tool.Mosaic, [new(1, 1), new(40, 30)], Color.Black, 3, 20, 16));
            return canvas.Export(selection);
        }
        static void CheckPixels(Bitmap image, Bitmap reference)
        {
            if (image.Size != reference.Size) throw new Exception("Size mismatch");
            for (int y = 0; y < reference.Height; y++)
            for (int x = 0; x < reference.Width; x++)
                if (image.GetPixel(x,y).ToArgb() != reference.GetPixel(x,y).ToArgb())
                {
                    Console.WriteLine($"DEMO pixel mismatch at ({x},{y}), DPI {image.HorizontalResolution} vs {reference.HorizontalResolution}");
                    throw new Exception("Pixel mismatch");
                }
        }
        foreach (bool enabled in new[] { true, false })
        foreach (bool conflict in new[] { false, true })
        {
            Console.WriteLine($"Starting DEMO enabled={enabled}, conflict={conflict}");
            int runs = 0, copies = 0, pins = 0;
            uint sequence = 1;
            using var pin = new PinForm();
            using var prompt = new AiPrompt(Crop(), selection,
                (image, text, token, progress) =>
                {
                    runs++;
                    CheckPixels(image, reference);
                    Console.WriteLine("PASS offset CanvasModel.Export, no pixels outside selection, canvas released");
                    return ChartGenerator.GenerateAsync(service, image, text, token, progress);
                }, () => enabled, (image, bounds) =>
                {
                    Console.WriteLine("Opening PinForm");
                    pin.ShowPicture(image, bounds);
                    pins++;
                }, () => sequence, async (image, _, original, token) =>
                {
                    Console.WriteLine($"In-memory delivery, changed={sequence != original}");
                    if (!ClipboardNative.IsCurrent(original, sequence)) return false;
                    await Task.Delay(10, token);
                    if (!ClipboardNative.IsCurrent(original, sequence)) return false;
                    CheckPixels(image, expected);
                    using var png = new MemoryStream();
                    image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                    var snapshot = new ClipboardSnapshot(0xC004, png.ToArray()).Decode()!;
                    using var decoded = snapshot.DecodeImage();
                    CheckPixels(decoded, expected);
                    // Use exactly the bitmap encoder used by CopyImageAsync.
                    var encode = typeof(ClipboardNative).GetMethod("EncodeDib",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, [typeof(Bitmap)])!;
                    var dib = new ClipboardSnapshot(ClipboardFormats.Dib, (byte[])encode.Invoke(null, [image])!);
                    using var fallback = dib.Decode()!.DecodeImage();
                    CheckPixels(fallback, expected);
                    Console.WriteLine("PASS PNG and DIB memory round trips, all generated pixels identical");
                    sequence++;
                    copies++;
                    return true;
                });
            prompt.Show();
            prompt.FormClosed += (_, _) => Console.WriteLine("Prompt closed");
            prompt.HandleDestroyed += (_, _) => Console.WriteLine("Prompt handle destroyed");
            Console.WriteLine("Prompt shown");
            await Task.Delay(50);
            var edit = prompt.Controls.OfType<TextBox>().Single();
            var submit = prompt.Controls.OfType<ActionButton>().Single(b => b.Primary);
            if (prompt.ActiveControl != edit || submit.Enabled) throw new Exception("Unexpected initial focus or state");
            SendMessage(edit.Handle, 0x0C, 0, "弄成柱状图");
            if (!submit.Enabled) throw new Exception("Generate disabled after WM_SETTEXT");
            if (enabled && !conflict) Save(prompt, "prompt");
            var timer = Stopwatch.StartNew();
            submit.PerformClick();
            Console.WriteLine("Submitted");
            if (submit.Enabled || runs != 1) throw new Exception("Submission not accepted");
            if (enabled && !conflict)
            {
                await Task.Delay(300);
                Save(prompt, "loading");
            }
            if (conflict) sequence++;
            async Task WaitAsync()
            {
                while (!prompt.IsDisposed && !submit.Enabled && timer.Elapsed.TotalSeconds < 245)
                    await Task.Delay(15);
            }
            await WaitAsync();
            Console.WriteLine("Generation finished");
            if (conflict)
            {
                if (sequence != 2 || copies != 0 || prompt.IsDisposed || submit.Text != "复制生成图片" || !submit.Enabled)
                    throw new Exception("Conflict recovery failed");
                if (enabled) Save(prompt, "recovery");
                Console.WriteLine("Recovering manually");
                submit.PerformClick();
                Console.WriteLine("Recovery click returned");
                await WaitAsync();
            }
            if (!prompt.IsDisposed || runs != 1 || copies != 1 || pins != (enabled ? 1 : 0) ||
                pin.Visible != enabled || enabled && (!pin.TopMost || !Screen.FromControl(pin).WorkingArea.Contains(pin.Bounds)))
                throw new Exception("Unexpected result: " + string.Join(" ", prompt.Controls.OfType<Label>().Select(l => l.Text)));
            Console.WriteLine("Verified counts and bounds");
            if (enabled)
            {
                if (!conflict) Save(pin, "pin");
                pin.Close();
                if (!pin.IsDisposed) throw new Exception("Pin remained open");
            }
            Console.WriteLine($"PASS real form, WM_SETTEXT, CPU model, memory clipboard pixels, conflict={conflict}, pins={pins}, dpi={edit.DeviceDpi}, {timer.ElapsedMilliseconds}ms");
        }
        if (!service.Loaded) throw new Exception("Expected resident model before closing forms");
        using var cancelForm = new AiPrompt(Crop(), selection, (image, text, token, progress) =>
            ChartGenerator.GenerateAsync(service, image, text, token, progress), () => true,
            (_, _) => throw new Exception("Cancelled result pinned"), () => 1,
            (_, _, _, _) => throw new Exception("Cancelled result copied"));
        cancelForm.Show();
        var input = cancelForm.Controls.OfType<TextBox>().Single();
        var start = cancelForm.Controls.OfType<ActionButton>().Single(b => b.Primary);
        var cancel = cancelForm.Controls.OfType<ActionButton>().Single(b => !b.Primary);
        input.Text = "弄成柱状图";
        start.PerformClick();
        await Task.Delay(500);
        if (start.Enabled || !service.Loaded || !service.Status.Busy || cancel.Text != "取消任务")
            throw new Exception("Missing real generation before cancellation");
        var stopping = Stopwatch.StartNew();
        cancel.PerformClick();
        while (!start.Enabled && stopping.Elapsed.TotalSeconds < 8) await Task.Delay(20);
        if (!start.Enabled || input.ReadOnly || input.Text != "弄成柱状图" || service.Loaded ||
            !cancelForm.Controls.OfType<Label>().Any(l => l.Text == "已取消。"))
            throw new Exception("Cancellation did not release engine and restore input");
        cancelForm.Close();
        Console.WriteLine($"PASS active CPU inference cancelled, prompt retained, engine unloaded in {stopping.ElapsedMilliseconds}ms");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup
    {
        public int Size;
        public nint Reserved;
        public string Desktop;
        public nint Title;
        public uint X, Y, Width, Height, XCount, YCount, Fill, Flags;
        public ushort Show, ReservedSize;
        public nint ReservedData, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct CreatedProcess { public nint Process, Thread; public int Id, ThreadId; }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string app, nint command, nint processAttr, nint threadAttr,
        bool inherit, int flags, nint env, string folder, ref Startup startup, out CreatedProcess process);
    [DllImport("kernel32")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32")] private static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? cls, string title);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int id);
    [DllImport("user32")] private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    private static void Smoke(string name)
    {
        if (Process.GetProcessesByName("WorKit").Length != 0 ||
            EventWaitHandle.TryOpenExisting(@"Local\WorKit.ShowSettings.v1", out _))
        {
            Console.WriteLine("SKIP packaged startup: another instance already present.");
            return;
        }
        string folder = AppContext.BaseDirectory;
        string data = Path.Combine(folder, name);
        var settings = new SettingsFile(Path.Combine(data, "WorKit"), folder);
        settings.Write(AppSettings.Default with { Recording = false });
        if (settings.Read(out var warning).Recording || warning != null) throw new Exception("Recording not disabled");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", data);
        var start = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = name };
        if (!CreateProcess(Path.Combine(folder, "WorKit.exe"), 0, 0, 0, false, 0, 0, folder, ref start, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        using var app = Process.GetProcessById(info.Id);
        try
        {
            var timer = Stopwatch.StartNew();
            nint tray = 0;
            while (!app.HasExited && timer.ElapsedMilliseconds < 12000)
            {
                tray = FindWindow(null, "WorKit.Tray");
                if (tray != 0 && GetWindowThreadProcessId(tray, out int id) == info.ThreadId && id == info.Id) break;
                tray = 0;
                Thread.Sleep(50);
            }
            if (tray == 0) throw new Exception("App window not found on hidden desktop");
            Thread.Sleep(2200);
            app.Refresh();
            Console.WriteLine($"No-model WorKit.exe idle WS {app.WorkingSet64} bytes private {app.PrivateMemorySize64} bytes");
            if (GetWindowThreadProcessId(tray, out int pid) != info.ThreadId || pid != info.Id ||
                !PostMessage(tray, 0x10, 0, 0) || !app.WaitForExit(8000) ||
                !GetExitCodeProcess(info.Process, out int code) || code != 0)
                throw new Exception("Packaged shutdown failed");
            Console.WriteLine("PASS release WorKit.exe startup and shutdown on hidden desktop, separate profile, recording off.");
        }
        finally
        {
            try { if (!app.HasExited) app.Kill(); }
            finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
        }
    }
}
