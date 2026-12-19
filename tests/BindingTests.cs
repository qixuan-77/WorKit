using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WorKit;

// Opt-in test windows only. No clipboard listener, global keys, input injection
// or screen capture. Route local mouse messages only to the test controls.
internal static class BindingTests
{
    public static int Run()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"binding-{Guid.NewGuid():N}")).FullName;
        try
        {
            using var controller = new ClipboardController(root, root,
                new HotkeyRegistration(new ShellTests.FakeHotkeys()), _ => throw new Exception("Storage warning"));
            var store = controller.Store;
            using var image = new Bitmap(240, 120);
            using (var g = Graphics.FromImage(image)) g.Clear(Color.Teal);
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Png);
            store.Add(ClipContent.FromText("DEMO 文字\r\n\t用于验证绑定"));
            store.Add(ClipContent.FromPng(stream.ToArray()));
            int pastes = 0;
            int monitor = 0;
            foreach (var screen in Screen.AllScreens)
            {
                using var panel = new HistoryPanel(controller, _ => pastes++, () => throw new Exception("Unexpected settings"));
                panel.ShowAt(screen.WorkingArea);
                var task = Exercise(panel, controller, screen.WorkingArea, root, monitor++);
                while (!task.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
                task.GetAwaiter().GetResult();
                if (pastes != 0) throw new Exception("Binding triggered paste");
                panel.Close();
            }
            if (monitor == 0) throw new Exception("No monitor available");
            Console.WriteLine($"PASS binding windows on {monitor} monitor(s), no paste. DEMO controls in {root}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL {ex}");
            return 1;
        }
    }

    private static async Task Exercise(HistoryPanel panel, ClipboardController controller, Rectangle work, string root, int monitor)
    {
        await Until(() => panel.ContainsFocus && panel.PreviewReady, "Panel not ready");
        var list = panel.Controls.OfType<HistoryList>().Single();
        int Scale(int value) => (int)Math.Round(value * Math.Min(panel.DeviceDpi / 96f,
            Math.Min(panel.Width / 680f, panel.Height / 328f)));
        Console.WriteLine($"DEMO display={work}, panel={panel.Bounds}, dpi={panel.DeviceDpi}");
        foreach (var (index, slot) in new[] { (0, -1), (1, 1), (0, 2), (1, -1), (0, 1), (1, 1) })
        {
            await Until(() => panel.ContainsFocus && panel.Enabled && list.Enabled, "History stayed disabled");
            var expected = Enumerable.Range(0, 10).Select(digit => controller.Store.Slot(digit)?.Id).ToArray();
            if (slot >= 0) expected[slot] = controller.Store.Entries[index].Id;
            var binding = new Point(list.Width - Scale(77), index * Scale(88) + Scale(62));
            Click(list, binding);
            try
            {
                await Until(() => Dialog() is { Visible: true }, "No binding dialog");
                await Task.Delay(100);
                var dialog = Dialog()!;
                var buttons = Descendants(dialog).OfType<Button>().Where(b => b.Text.StartsWith("Alt+")).ToList();
                if (buttons.Count != 10) throw new Exception("Missing digit buttons");
                var cancel = (Button)dialog.CancelButton!;
                var blocked = buttons.Append(cancel).Where(button => !Hittable(button, Center(button))).ToArray();
                Console.WriteLine($"row={index}, slot={slot}, bounds={dialog.Bounds}, foreground={GetForegroundWindow() == dialog.Handle}, " +
                    $"capture={GetCapture() != 0}, topmost={Topmost(dialog)}, ownerAbove={Above(panel, dialog)}, " +
                    $"ownerEnabled={IsWindowEnabled(panel.Handle)}, blocked={blocked.Length}");
                if (GetForegroundWindow() != dialog.Handle || !dialog.ContainsFocus || GetCapture() != 0 ||
                    !work.Contains(dialog.Bounds) || Above(panel, dialog) || blocked.Length != 0)
                    throw new Exception("Binding dialog hidden, outside the source monitor, or not clickable.");
                if (slot == 1 && index == 0)
                {
                    using var preview = new Bitmap(dialog.Width, dialog.Height);
                    dialog.DrawToBitmap(preview, new Rectangle(Point.Empty, preview.Size));
                    preview.Save(Path.Combine(root, $"dialog-{monitor}.png"), ImageFormat.Png);
                }
                var target = slot == -1 ? cancel : buttons.Single(b => b.Text == $"Alt+{slot}");
                var old = slot >= 0 ? controller.Store.Slot(slot) : null;
                Click(target, Center(target));
                if (old != null && old.Id != controller.Store.Entries[index].Id)
                {
                    await ConfirmReplacement(dialog, approve: false);
                    await Until(() => dialog.ContainsFocus && Hittable(target, Center(target)), "Confirmation left binding disabled");
                    if (controller.Store.Slot(slot)?.Id != old.Id) throw new Exception("Decline replaced a slot");
                    Click(target, Center(target));
                    await ConfirmReplacement(dialog, approve: true);
                }
                await Until(() => Dialog() == null && panel.Enabled && list.ContainsFocus, "Failed to return to the list");
                for (int i = 0; i < expected.Length; i++)
                    if (controller.Store.Slot(i)?.Id != expected[i]) throw new Exception($"Unexpected Alt+{i} content");
            }
            finally { Dialog()?.Close(); }
        }
    }

    private static SettingsBinding? Dialog() => Application.OpenForms.OfType<SettingsBinding>().SingleOrDefault();

    // A second modal layer is required when replacing a previous binding.
    // Only inspect a native confirmation owned by our own test dialog.
    private static async Task ConfirmReplacement(SettingsBinding owner, bool approve)
    {
        nint OwnedPrompt()
        {
            nint window = GetForegroundWindow();
            return window != 0 && GetWindow(window, 4 /* GW_OWNER */) == owner.Handle ? window : 0;
        }
        await Until(() => OwnedPrompt() != 0, "Replacement confirmation did not activate");
        nint prompt = OwnedPrompt();
        try
        {
            int id = approve ? 6 : 7; // IDYES / IDNO
            nint button = 0;
            bool Ready()
            {
                button = GetDlgItem(prompt, id);
                return button != 0 && GetWindowRect(button, out var bounds) && OwnedPrompt() == prompt &&
                    WindowFromPoint(new Point((bounds.Left + bounds.Right) / 2, (bounds.Top + bounds.Bottom) / 2)) == button;
            }
            await Until(Ready, "Cannot click replacement confirmation");
            Console.WriteLine($"confirmation={id}, active={OwnedPrompt() == prompt}, button={GetDlgItem(prompt, id) != 0}, " +
                $"topmost={(GetWindowLong(prompt, -20) & 8) != 0}, ownerAbove={Above(owner, prompt)}, hit={Ready()}");
            if (Above(owner, prompt) || !Ready() || !PostMessage(prompt, 0x111, id, button))
                throw new Exception("Confirmation failed");
            await Until(() => OwnedPrompt() != prompt, "Replacement dialog stayed open");
        }
        finally
        {
            if (prompt != 0 && OwnedPrompt() == prompt) PostMessage(prompt, 0x111, 7, GetDlgItem(prompt, 7));
        }
    }

    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static async Task Until(Func<bool> ready, string error)
    {
        long end = Environment.TickCount64 + 3500;
        while (!ready())
        {
            if (Environment.TickCount64 > end) throw new TimeoutException(error);
            await Task.Delay(20);
        }
    }

    private static bool Topmost(Form dialog) => (GetWindowLong(dialog.Handle, -20) & 8) != 0;
    private static bool Above(Form owner, Form dialog) => Above(owner, dialog.Handle);
    private static bool Above(Form owner, nint handle)
    {
        for (int i = 0; i < 256 && handle != 0; i++)
        {
            handle = GetWindow(handle, 3 /* GW_HWNDPREV */);
            if (handle == owner.Handle) return true;
        }
        return false;
    }
    private static Point Center(Control control) => new(control.Width / 2, control.Height / 2);
    private static bool Hittable(Control control, Point point) => control.Visible && control.Enabled &&
        control.ClientRectangle.Contains(point) && WindowFromPoint(control.PointToScreen(point)) == control.Handle;

    private static void Click(Control control, Point client)
    {
        if (!Hittable(control, client) || control.FindForm()?.Handle != GetForegroundWindow())
            throw new Exception("Control is obscured or inactive");
        int position = client.X | (client.Y << 16);
        if (!PostMessage(control.Handle, 0x200, 0, position) ||
            !PostMessage(control.Handle, 0x201, 1, position) ||
            !PostMessage(control.Handle, 0x202, 0, position)) throw new Exception("Mouse messages failed");
    }

    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint GetCapture();
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern bool PostMessage(nint hwnd, uint msg, nint wp, nint lp);
}
