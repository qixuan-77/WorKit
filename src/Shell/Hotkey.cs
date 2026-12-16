using System.Runtime.InteropServices;

namespace WorKit;

internal readonly record struct Hotkey(Keys KeysData)
{
    public static Hotkey Default => new(Keys.Control | Keys.Alt | Keys.A);
    public uint KeyCode => (uint)(KeysData & Keys.KeyCode);

    // RegisterHotKey uses MOD_ALT, MOD_CONTROL, MOD_SHIFT, not Keys.Modifiers.
    public uint Modifiers => ((KeysData & Keys.Alt) != 0 ? 1u : 0u)
                           | ((KeysData & Keys.Control) != 0 ? 2u : 0u)
                           | ((KeysData & Keys.Shift) != 0 ? 4u : 0u);

    public static bool TryCreate(Keys input, out Hotkey result)
    {
        result = default;
        if (input == (Keys.Alt | Keys.F4)) return false;
        Keys code = input & Keys.KeyCode;
        bool function = code >= Keys.F1 && code <= Keys.F24 && code != Keys.F12;
        bool letterOrDigit = (code >= Keys.A && code <= Keys.Z) ||
                             (code >= Keys.D0 && code <= Keys.D9);
        if (!function && (!letterOrDigit || (input & (Keys.Control | Keys.Alt)) == 0))
            return false;
        if ((input & ~(Keys.KeyCode | Keys.Control | Keys.Alt | Keys.Shift)) != 0)
            return false;
        result = new Hotkey(input);
        return true;
    }

    public static bool TryParse(string text, out Hotkey value)
    {
        value = default;
        var parts = text.Trim().ToUpperInvariant().Split('+');
        Keys modifiers = Keys.None;
        foreach (string token in parts[..^1])
        {
            var modifier = token switch
            {
                "CTRL" => Keys.Control,
                "ALT" => Keys.Alt,
                "SHIFT" => Keys.Shift,
                _ => Keys.None,
            };
            if (modifier == Keys.None || (modifiers & modifier) != 0) return false;
            modifiers |= modifier;
        }

        var key = parts[^1];
        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]))
            return TryCreate(modifiers | (Keys)key[0], out value);
        if (key.Length is 2 or 3 && key[0] == 'F' && key[1] != '0' &&
            int.TryParse(key.AsSpan(1), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 24)
            return TryCreate(modifiers | (Keys)((int)Keys.F1 + n - 1), out value);
        return false;
    }

    public override string ToString()
    {
        string key = KeyCode >= (uint)Keys.F1
            ? $"F{KeyCode - (uint)Keys.F1 + 1}"
            : ((char)KeyCode).ToString();
        return ((KeysData & Keys.Control) != 0 ? "Ctrl+" : "") +
               ((KeysData & Keys.Alt) != 0 ? "Alt+" : "") +
               ((KeysData & Keys.Shift) != 0 ? "Shift+" : "") + key;
    }
}

internal static class HotkeyStore
{
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "WorKit.hotkey");

    public static Hotkey Read(out string? warning)
    {
        warning = null;
        try
        {
            if (!File.Exists(FilePath)) return Hotkey.Default;
            if (new FileInfo(FilePath).Length < 128 &&
                Hotkey.TryParse(File.ReadAllText(FilePath), out var key)) return key;
            warning = "快捷键配置无效，已尝试使用默认组合。请重新保存。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warning = "无法读取快捷键配置，已尝试使用默认组合。请检查应用目录权限。";
        }
        return Hotkey.Default;
    }

    public static void Write(Hotkey key)
    {
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, key.ToString());
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

internal sealed class HotkeyRegistration(IntPtr handle) : IDisposable
{
    private const uint NoRepeat = 0x4000;
    private int _activeId;
    public Hotkey? Active { get; private set; }
    public bool Matches(IntPtr id) => Active.HasValue && id == _activeId;

    // Keep the previous registration working until both new registration and save succeed.
    public string? Apply(Hotkey key, bool save)
    {
        bool changed = Active != key;
        int candidate = _activeId == 1 ? 2 : 1;
        if (changed && !RegisterHotKey(handle, candidate, key.Modifiers | NoRepeat, key.KeyCode))
        {
            int error = Marshal.GetLastWin32Error();
            return error == 1409
                ? $"{key} 已被占用，请尝试其他组合。"
                : $"无法注册 {key}（系统错误 {error}），请尝试其他组合。";
        }

        if (save)
        {
            try { HotkeyStore.Write(key); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (changed) UnregisterHotKey(handle, candidate);
                return "无法保存设置，请确认应用目录可写且 WorKit.hotkey 未被占用。";
            }
        }

        if (changed)
        {
            if (Active.HasValue) UnregisterHotKey(handle, _activeId);
            _activeId = candidate;
            Active = key;
        }
        return null;
    }

    public void Dispose()
    {
        if (Active.HasValue) UnregisterHotKey(handle, _activeId);
        Active = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
