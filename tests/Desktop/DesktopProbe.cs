using System.Diagnostics;

namespace WorKit.DesktopTests;

// A black-box test of a freshly extracted build. This test intentionally changes
// the clipboard and the test copy's shortcut. It never reads prior clipboard data.
internal static partial class DesktopProbe
{
    private const string Tray = "WorKit.Tray";
    private const string Settings = "WorKit · 快捷键设置";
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
        bool editorOnly = args.Length == 3 && args[2] == "--editor-only";
        if ((!editorOnly && args.Length != 2) || args[1] != "--allow-clipboard" || !Path.IsPathFullyQualified(args[0])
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
            Check(!File.Exists(Config), "Use a freshly extracted copy without WorKit.hotkey.");
            Check(Environment.UserInteractive, "Requires an interactive Windows session.");
            Screens = Screen.AllScreens.Select(s => s.Bounds).OrderBy(s => s.Top).ThenBy(s => s.Left).ToArray();
            Virtual = SystemInformation.VirtualScreen;
            Console.WriteLine($"Virtual screen {Virtual}, monitors {string.Join(" ", Screens)}");
            Check(Screens.Length > 0, "No monitor.");
            CheckIdle();
            Shortcut = new[] { Keys.F9, Keys.F10, Keys.F11, Keys.F8, Keys.F20, Keys.F21 }
                .Select(k => k | Keys.Control | Keys.Shift).First(Available);

            CoverDisplays();
            Foreground(Covers[0].Handle);
            Start();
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
            Check(File.ReadAllText(Config).Trim() == combination && !Available(Shortcut), "Wrong key registered.");
            Stop();
            Start();
            Wait(() => !Available(Shortcut), "Hotkey not registered after restart.");
            Check(Find(Settings) == 0, "Unexpected conflict on restart.");
            Console.WriteLine($"T03 PASS saved {combination}, restarted, registered. Single instance PASS.");

            if (!editorOnly) VerifyCapture();
            ExtraTests();
            Check(KnownPins.Count == 3 && Pins().SetEquals(KnownPins), "Expected three pins before tray exit.");
            VerifyTrayExit();
            Stop();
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
            try { Stop(); }
            catch (Exception ex) { Console.Error.WriteLine("Cleanup failed: " + ex.Message); Failures++; }
            foreach (var form in Covers) form.Dispose();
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

    private static string Config => Path.Combine(Path.GetDirectoryName(Executable)!, "WorKit.hotkey");

    private static void CheckIdle()
    {
        var processes = Process.GetProcessesByName("WorKit");
        foreach (var p in processes) p.Dispose();
        Check(processes.Length == 0, "A WorKit process is already running. No test started.");
    }

    private static Process Launch() => Process.Start(new ProcessStartInfo(Executable)
    {
        WorkingDirectory = Path.GetDirectoryName(Executable)!, UseShellExecute = false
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
        do { Application.DoEvents(); Thread.Sleep(5); } while (timer.ElapsedMilliseconds < ms);
    }

    private static Point Center(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    private static Point Offset(Point pt, int dx, int dy) => new(pt.X + dx, pt.Y + dy);
    private static Point End(Rectangle r) => new(r.Right, r.Bottom);
}
