using System.Windows.Forms;

namespace WorKit;

internal static class ShellTests
{
    public static void Run()
    {
        if (Hotkey.Default.ToString() != "Alt+F1" || Hotkey.Default.Modifiers != 1 ||
            Hotkey.Default.KeyCode != 0x70 || Hotkey.History.ToString() != "Alt+F2" ||
            !Hotkey.TryParse("Ctrl+Alt+A", out var legacy) || legacy.Modifiers != 3 || legacy.KeyCode != 0x41)
            throw new InvalidOperationException("Default hotkey or Win32 mapping changed");

        foreach (string input in new[] { "ctrl+alt+a", " Ctrl+7\r\n", "Shift+Alt+F24", "F9" })
            if (!Hotkey.TryParse(input, out _))
                throw new InvalidOperationException($"Rejected valid hotkey: {input}");

        foreach (string input in new[] { "", "Ctrl+", "Ctrl++K", "X", "Shift+B", "7",
            "Ctrl+Ctrl+A", "Win+3", "Ctrl+D0", "Alt+F4", "F0", "F01", "F25", "F12",
            "Ctrl+Alt+F12", "Ctrl+A+V", "Ctrl+Alt+中文", "Ctrl+Shift+Escape" })
            if (Hotkey.TryParse(input, out _))
                throw new InvalidOperationException($"Accepted invalid hotkey: {input}");

        int combinations = 0;
        for (int modifiers = 0; modifiers <= 7; ++modifiers)
        for (int code = 0; code < 256; ++code)
        {
            var keys = (Keys)code;
            if ((modifiers & 1) != 0) keys |= Keys.Alt;
            if ((modifiers & 2) != 0) keys |= Keys.Control;
            if ((modifiers & 4) != 0) keys |= Keys.Shift;
            if (!Hotkey.TryCreate(keys, out var hotkey)) continue;
            if (hotkey.Modifiers != modifiers || hotkey.KeyCode != code ||
                !Hotkey.TryParse(hotkey.ToString(), out var parsed) || parsed != hotkey)
                throw new InvalidOperationException($"Hotkey round trip failed: {keys}");
            ++combinations;
        }
        // 36 alphanumerics with Ctrl or Alt, 23 allowed F keys, excluding Alt+F4.
        if (combinations != 36 * 6 + 23 * 8 - 1)
            throw new InvalidOperationException($"Unexpected number of shortcuts: {combinations}");
        SettingsMigration();
        Registrations();
    }

    private static void Check(bool result)
    {
        if (!result) throw new InvalidOperationException("Settings or registration contract failed");
    }

    private static string TestDirectory() =>
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"shell-{Guid.NewGuid():N}")).FullName;

    private static void SettingsMigration()
    {
        foreach (var old in new[] { null, "Ctrl+Alt+A", "Alt+F2", "Ctrl+Shift+F8", "Alt+9" })
        {
            string root = TestDirectory(), legacy = Path.Combine(root, "WorKit.hotkey");
            if (old != null) File.WriteAllText(legacy, old);
            var file = new SettingsFile(root, root);
            var initial = file.Read(out var warning);
            Check(warning == null && initial.Capture.ToString() ==
                (old is null or "Ctrl+Alt+A" ? "Alt+F1" : old) && initial.History == Hotkey.History);
            Check(initial.Recording && initial.MaxCount == 200 && initial.MaxBytes == 256L << 20);
            foreach (var position in Enum.GetValues<PanelPosition>())
            {
                var updated = initial with { Position = position, Recording = false, MaxCount = 46, MaxMiB = 35 };
                file.Write(updated);
                Check(new SettingsFile(root, root).Read(out warning) == updated && warning == null);
            }
            Check(old == null ? !File.Exists(legacy) : File.ReadAllText(legacy) == old);
        }
        string directory = TestDirectory(), path = Path.Combine(directory, "WorKit.settings.json");
        File.WriteAllText(path, "{\"Version\":99}");
        var newer = new SettingsFile(directory, directory);
        Check(!newer.Read(out var problem).Recording && problem != null);
        try { newer.Write(AppSettings.Default); throw new Exception("Future settings overwritten"); }
        catch (InvalidDataException) { Check(File.ReadAllText(path) == "{\"Version\":99}"); }

        string blocked = Path.Combine(directory, "readonly");
        File.WriteAllText(blocked, "file");
        File.WriteAllText(Path.Combine(directory, "WorKit.hotkey"), "Ctrl+4");
        Check(new SettingsFile(blocked, directory).Read(out problem).Capture.ToString() == "Ctrl+4" && problem != null);
    }

    internal sealed class FakeHotkeys : IHotkeyApi
    {
        public Dictionary<int, (uint Modifiers, uint Code)> Held { get; } = [];
        public uint Occupied;
        public int Register(int id, uint modifiers, uint code)
        {
            Check((modifiers & 0x4000) != 0 && id is > 0 and <= 0xbfff);
            if (Occupied == code || Held.ContainsValue((modifiers, code))) return 1409;
            Held.Add(id, (modifiers, code));
            return 0;
        }
        public void Release(int id) => Check(Held.Remove(id));
    }

    private static void Registrations()
    {
        var api = new FakeHotkeys { Occupied = (uint)Keys.F1 };
        using var keys = new HotkeyRegistration(api);
        var setting = AppSettings.Default;
        string? Apply(AppSettings value, bool all, Func<Task>? persist) =>
            keys.ApplyAsync(value.Bindings(_ => all), persist).GetAwaiter().GetResult();
        Task Save() => Task.CompletedTask;
        Check(Apply(setting, false, null) == null && api.Held.Count == 1 &&
            keys.Active(Hotkey.Panel) == Hotkey.History && keys.Warning != null);
        api.Occupied = 0;
        Check(Apply(setting, false, Save) == null && api.Held.Count == 2);
        Check(Apply(setting with { History = Hotkey.Default }, false, Save) != null && api.Held.Count == 2);
        var changed = setting with { Capture = new(Keys.Control | Keys.F6), History = new(Keys.Shift | Keys.F7) };
        api.Occupied = (uint)Keys.F7;
        Check(Apply(changed, false, Save) != null && api.Held.Count == 2 && keys.Active(Hotkey.Panel) == Hotkey.History);
        api.Occupied = 0;
        try { Apply(changed, true, () => throw new IOException()); throw new Exception("Did not fail"); }
        catch (IOException) { Check(api.Held.Count == 2 && keys.Active(Hotkey.Screenshot) == Hotkey.Default); }
        Check(Apply(changed, true, Save) == null && api.Held.Count == 12);
        for (int i = 0; i < 10; i++)
        {
            int id = api.Held.Single(pair => pair.Value == (0x4001u, 0x30u + (uint)i)).Key;
            Check(keys.Resolve(id, out var binding) && binding == (i, Hotkey.Digit(i)));
        }
        Check(Apply(changed with { Capture = changed.History, History = changed.Capture }, false, Save) == null
            && keys.Active(Hotkey.Panel) == changed.Capture && api.Held.Count == 2);
        Check(Apply(setting with { Capture = Hotkey.History }, false, null) == null &&
            keys.Active(Hotkey.Screenshot) == Hotkey.History && keys.Active(Hotkey.Panel) == null && keys.Warning != null);
        Check(Apply(setting, false, Save) == null && keys.Warning == null);
        keys.Dispose();
        Check(api.Held.Count == 0);
    }
}
