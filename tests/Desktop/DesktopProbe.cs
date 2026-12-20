using System.Diagnostics;

namespace WorKit.DesktopTests;

// A black-box test of a freshly extracted build. This test intentionally changes
// the clipboard and the test copy's shortcut. It never reads prior clipboard data.
internal static partial class DesktopProbe
{
    private const string Tray = "WorKit.Tray";
    private const string Settings = "WorKit · 设置";
    private const string Capture = "WorKit · 截图";
    private static string Executable = "";
    private static Process App = null!;
    private static Rectangle[] Screens = [];
    private static Rectangle Virtual;
    private static readonly List<Form> Covers = [];
    private static Keys Shortcut;
    private static (nint hwnd, uint id)? TrayIcon;
    private static int Failures;
    static partial void ExtraTests();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--guard-test"]) return CheckGuards();
        bool editorOnly = args.Length == 3 && args[2] == "--editor-only";
        bool clipboardOnly = args.Length == 3 && args[2] == "--clipboard-only";
        bool smoke = args is [_, "--smoke"];
        bool ai = args is [_, "--allow-clipboard", "--ai", _];
        if ((!editorOnly && !clipboardOnly && !ai && args.Length != 2) || (!smoke && args[1] != "--allow-clipboard") || !Path.IsPathFullyQualified(args[0])
            || !string.Equals(Path.GetFileName(args[0]), "WorKit.exe", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Usage: Desktop.exe <absolute-path-to-fresh-WorKit.exe> --allow-clipboard");
            return 2;
        }
        ApplicationConfiguration.Initialize();
        try
        {
            Executable = Path.GetFullPath(args[0]);
            Check(File.Exists(Executable), "Executable not found.");
            Check(Executable.Split(Path.DirectorySeparatorChar).Contains(".work", StringComparer.OrdinalIgnoreCase),
                "Use a fresh verification copy under .work.");
            Check(Executable[1] == ':' && new DriveInfo(Executable[..3]).DriveType == DriveType.Fixed,
                "Test profile requires a local fixed disk.");
            Check((!Directory.Exists(Profile) || ai && Directory.Exists(Path.Combine(Profile,"WorKit","AI")) &&
                !File.Exists(Config) && !Directory.Exists(Path.Combine(Profile,"WorKit","WorKit.data"))) &&
                !File.Exists(Path.Combine(Path.GetDirectoryName(Executable)!, "WorKit.hotkey")),
                "Use a freshly extracted copy without test data or legacy configuration.");
            Check(Environment.UserInteractive, "Requires an interactive Windows session.");
            Screens = Screen.AllScreens.Select(s => s.Bounds).OrderBy(s => s.Top).ThenBy(s => s.Left).ToArray();
            Virtual = SystemInformation.VirtualScreen;
            Console.WriteLine($"Virtual screen {Virtual}, monitors {string.Join(" ", Screens)}");
            Check(Screens.Length > 0, "No monitor.");
            CheckIdle();
            Check(AltAvailable(Keys.F2) && AltAvailable(Keys.D1) && AltAvailable(Keys.D2),
                "Alt+F2/1/2 already used. Refusing to trigger another application's hotkeys.");
            bool captureAvailable = AltAvailable(Keys.F1);
            Shortcut = new[] { Keys.F9, Keys.F10, Keys.F11, Keys.F8, Keys.F20, Keys.F21 }
                .Select(k => k | Keys.Control | Keys.Shift).First(Available);

            if (smoke)
            {
                // Disable recording before launching. Do not open the clipboard or send input.
                WriteDemoConfig();
                Start();
                Pause(2200);
                Check(!App.HasExited && !Available(Shortcut) && Find(Settings) == 0, "Startup or registration failed.");
                App.Refresh();
                Console.WriteLine($"Idle WS {App.WorkingSet64} bytes, private {App.PrivateMemorySize64} bytes.");
                Stop();
                Console.WriteLine("PASS packaged startup, registered shortcut, shutdown, released shortcut.");
                return 0;
            }
            if (ai)
            {
                VerifyAi(args[3]);
                return 0;
            }
            CoverDisplays();
            Foreground(Covers[0].Handle);
            Start();
            Wait(() => !AltAvailable(Keys.F2) && (!captureAvailable || !AltAvailable(Keys.F1)),
                "Default shortcuts not registered.");
            Check(AltAvailable(Keys.D1) && AltAvailable(Keys.D2), "Unbound digits registered.");
            Console.WriteLine($"K01 K08 default history registered, digits free, Alt+F1 available before launch={captureAvailable}.");
            if (captureAvailable && Find(Settings) == 0)
            {
                var chosen = Shortcut;
                Shortcut = Keys.Alt | Keys.F1;
                try { Cancel(BeginCapture()); }
                finally { Shortcut = chosen; }
                Console.WriteLine("K01 PASS Alt+F1 opened the capture overlay.");
            }
            using (var duplicate = Launch())
                Check(duplicate.WaitForExit(7000) && duplicate.ExitCode == 0, "Duplicate instance did not exit.");
            Wait(() => IsWindowVisible(Find(Settings)), "Settings not shown after second launch.");
            var settings = Find(Settings);
            Foreground(settings);
            Check(Available(Shortcut), "Selected test hotkey is no longer free.");
            Press(settings, Shortcut);
            Press(settings, Keys.Enter);
            Wait(() => Find(Settings) == 0 && File.Exists(Config), "Settings not saved.");
            var combination = "Ctrl+Shift+" + (Shortcut & Keys.KeyCode);
            using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Config)))
                Check(json.RootElement.GetProperty("Capture").GetString() == combination &&
                      json.RootElement.GetProperty("History").GetString() == "Alt+F2" &&
                      !Available(Shortcut), "Wrong key registered.");
            Stop();
            Check(AltAvailable(Keys.F2), "History hotkey not released.");
            Start();
            Wait(() => !Available(Shortcut) && !AltAvailable(Keys.F2), "Hotkey not registered after restart.");
            Check(Find(Settings) == 0, "Unexpected conflict on restart.");
            Console.WriteLine($"T03 PASS saved {combination}, restarted, registered. Single instance PASS.");

            if (!editorOnly)
            {
                VerifyClipboardHistory();
                if (clipboardOnly)
                {
                    Stop();
                    Check(AltAvailable(Keys.F2) && AltAvailable(Keys.D1) && AltAvailable(Keys.D2),
                        "Clipboard keys not released at exit.");
                    Console.WriteLine("K10 PASS clipboard-only run, all active test shortcuts released.");
                    return 0;
                }
                VerifyCapture();
            }
            ExtraTests();
            Check(KnownPins.Count == 3 && Pins().SetEquals(KnownPins), "Expected three pins before tray exit.");
            VerifyTrayExit();
            Stop();
            Check(AltAvailable(Keys.F2) && AltAvailable(Keys.D1) && AltAvailable(Keys.D2),
                "Clipboard keys not released at exit.");
            Check(!KnownPins.Any(IsWindowVisible), "Pin still visible after tray shutdown.");
            Console.WriteLine("T19 PASS process ended and hotkey released.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL " + ex);
            Failures++;
        }
        finally
        {
            ReleaseCovers();
            try { Stop(); }
            catch (Exception ex) { Console.Error.WriteLine("Cleanup failed: " + ex.Message); Failures++; }
        }
        return Failures == 0 ? 0 : 1;
    }

    private static void VerifyCapture()
    {
        // Test Escape against the actual initial sequence, without reading,
        // replacing or persisting the previous clipboard contents.
        Pause(150);
        uint sequence = GetClipboardSequenceNumber();
        var first = BeginCapture();
        Console.WriteLine("T02 PASS global shortcut from another process.");
        Drag(first, Center(Screens[0]), Offset(Center(Screens[0]), 150, 90));
        Cancel(first);
        Check(sequence == GetClipboardSequenceNumber(), "Escape changed clipboard sequence.");
        Console.WriteLine("T14 PASS clipboard sequence unchanged on Escape.");
        VerifyDisplays();
        VerifyMoveAndResize();
        VerifyDoneButton();
        VerifyRepetition();
    }

    private static string Profile => Path.Combine(Path.GetDirectoryName(Executable)!, "demo-user");
    private static string Config => Path.Combine(Profile, "WorKit", "WorKit.settings.json");

    private static void CheckIdle()
    {
        var processes = Process.GetProcessesByName("WorKit");
        foreach (var p in processes) p.Dispose();
        Check(processes.Length == 0, "A WorKit process is already running. No test started.");
    }

    private static Process Launch() => Process.Start(new ProcessStartInfo(Executable)
    {
        WorkingDirectory = Path.GetDirectoryName(Executable)!, UseShellExecute = false,
        Environment = { ["LOCALAPPDATA"] = Profile }
    }) ?? throw new InvalidOperationException("Process creation failed.");

    private static void Start()
    {
        CheckIdle();
        App = Launch();
        Wait(() => !App.HasExited && Find(Tray) != 0, "Tray window not found.", 12000);
        for (int i = 0; i < 20 && !FindTrayIcon(); ++i) Pause(100);
        if (TrayIcon is { } icon)
            Console.WriteLine($"T01 PASS pid {App.Id}, notification icon id {icon.id} found by shell.");
        else
            Console.WriteLine($"T01 PARTIAL pid {App.Id}, hidden window present, icon rectangle unavailable.");
    }

    private static void Stop()
    {
        if (App == null) return;
        if (!App.HasExited)
        {
            var hwnd = Find(Tray);
            Check(hwnd != 0 && PostMessage(hwnd, 0x0010, 0, 0), "Could not send WM_CLOSE to test instance.");
            Check(App.WaitForExit(8000), "Test process did not exit.");
        }
        int code = App.ExitCode;
        App.Dispose();
        App = null!;
        Check(code == 0, $"Test application exit code {code}.");
        Check(Available(Shortcut), "Test shortcut not released.");
        if (TrayIcon is { } icon)
        {
            Wait(() => !HasTrayIcon(icon.hwnd, icon.id), "Notification icon remains after exit.");
            Console.WriteLine("T19 notification icon removed.");
            TrayIcon = null;
        }
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Wait(Func<bool> ready, string reason, int ms = 5000)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.ElapsedMilliseconds > ms) throw new TimeoutException(reason);
            Pause(25);
        }
    }

    private static void Pause(int ms)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            if (_abort) throw new OperationCanceledException("Desktop test stopped by user or safety timeout.");
            Thread.Sleep(5);
        } while (timer.ElapsedMilliseconds < ms);
    }

    private static Point Center(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    private static Point Offset(Point pt, int dx, int dy) => new(pt.X + dx, pt.Y + dy);
    private static Point End(Rectangle r) => new(r.Right, r.Bottom);
}
