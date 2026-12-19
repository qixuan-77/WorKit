using System.Runtime.InteropServices;

namespace WorKit;

internal readonly record struct Hotkey(Keys KeysData)
{
    public const int Screenshot = -2, Panel = -1;
    public static Hotkey Default => new(Keys.Alt | Keys.F1);
    public static Hotkey History => new(Keys.Alt | Keys.F2);
    public static Hotkey Digit(int digit) => new(Keys.Alt | (Keys.D0 + digit));
    public bool Reserved => KeysData == (Keys.Control | Keys.V) ||
        (KeysData & Keys.Modifiers) == Keys.Alt && ((KeysData & Keys.KeyCode) is
            >= Keys.D0 and <= Keys.D9 or >= Keys.F3 and <= Keys.F12);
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

internal interface IHotkeyApi
{
    int Register(int id, uint modifiers, uint code);
    void Release(int id);
}

internal sealed class NativeHotkeys(nint handle) : IHotkeyApi
{
    public int Register(int id, uint modifiers, uint code) =>
        RegisterHotKey(handle, id, modifiers, code) ? 0 : Marshal.GetLastWin32Error();

    public void Release(int id) => UnregisterHotKey(handle, id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}

// All registration changes run on the window thread. Retain existing handles
// until the new set is persisted. Swapping two actions needs no re-registration.
internal sealed class HotkeyRegistration(IHotkeyApi api) : IDisposable
{
    private const uint NoRepeat = 0x4000;
    private Dictionary<int, Hotkey> _requested = [];
    private Dictionary<int, (int Action, Hotkey Key)> _active = [];
    private Dictionary<int, string> _errors = [];
    private readonly HashSet<int> _held = [];
    private int _next;
    private bool _disposed;

    public bool Resolve(nint id, out (int Action, Hotkey Key) binding) => _active.TryGetValue((int)id, out binding);
    public Hotkey? Active(int action) => _active.Values.Where(x => x.Action == action).Select(x => (Hotkey?)x.Key).FirstOrDefault();
    public string Status(int action) => Active(action) != null ? "已注册" : _errors.GetValueOrDefault(action, "未绑定");
    public bool HasPasteKey => _active.Values.Any(x => x.Key.KeysData == (Keys.Control | Keys.V));
    public string? Warning => _errors.Count == 0 ? null :
        string.Join("，", _errors.Select(e => $"{Name(e.Key)} {_requested[e.Key]} {e.Value}")) + "。请在设置中调整。";
    private static string Name(int action) => action switch
    {
        Hotkey.Screenshot => "截图", Hotkey.Panel => "历史面板", _ => "快捷粘贴"
    };

    public async Task<string?> ApplyAsync(Dictionary<int, Hotkey> wanted, Func<Task>? persist = null, int? binding = null)
    {
        var staged = new Dictionary<int, (int Action, Hotkey Key)>();
        var errors = new Dictionary<int, string>();
        var owners = new Dictionary<Hotkey, int>();
        try
        {
            foreach (var (action, key) in wanted)
            {
                bool modified = !_requested.TryGetValue(action, out var previous) || previous != key;
                if (!owners.TryAdd(key, action))
                {
                    int first = owners[key];
                    if (persist != null && (modified || binding == action || _requested.GetValueOrDefault(first) != key))
                        return $"{key} 同时用于{ Name(first) }和{ Name(action) }，请更换组合。";
                    errors[action] = "组合冲突";
                    continue;
                }
                if (persist != null && modified && action < 0 && key.Reserved)
                    return $"{key} 为系统、固定粘贴或后续功能预留，请更换组合。";

                int id = _active.FirstOrDefault(x => x.Value.Key == key).Key;
                if (id == 0)
                {
                    do { _next = _next % 0xbfff + 1; } while (_held.Contains(_next));
                    id = _next;
                    int error = api.Register(id, key.Modifiers | NoRepeat, key.KeyCode);
                    if (error != 0)
                    {
                        errors[action] = error == 1409 ? "外部占用" : $"错误 {error}";
                        if (persist != null && (modified || action == binding))
                            return $"{Name(action)} {key} 注册失败（{errors[action]}），请更换组合或解除其他软件的占用。";
                        continue;
                    }
                    _held.Add(id);
                }
                staged.Add(id, (action, key));
            }

            if (persist != null) await persist();
            if (_disposed) return "应用正在退出。";
            _active = staged;
            _requested = wanted;
            _errors = errors;
            return null;
        }
        finally
        {
            foreach (int id in _held.Except(_active.Keys).ToArray())
            {
                api.Release(id);
                _held.Remove(id);
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (int id in _held) api.Release(id);
        _held.Clear();
        _active.Clear();
    }
}
