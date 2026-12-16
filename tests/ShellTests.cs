using System.Windows.Forms;

namespace WorKit;

internal static class ShellTests
{
    public static void Run()
    {
        if (Hotkey.Default.ToString() != "Ctrl+Alt+A" || Hotkey.Default.Modifiers != 3 ||
            Hotkey.Default.KeyCode != 0x41)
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
    }
}
