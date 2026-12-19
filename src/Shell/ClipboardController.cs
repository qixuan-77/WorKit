namespace WorKit;

// Settings, slot persistence and hotkey swaps share one serialized UI transaction.
// Clipboard ingestion and large content reads are independent background work.
internal sealed class ClipboardController : IDisposable
{
    private readonly SettingsFile _file;
    private readonly HotkeyRegistration _keys;
    private readonly Action<string> _report;
    private string? _warning;
    private bool _busy;
    private bool _disposed;
    public AppSettings Settings { get; private set; }
    public HistoryStore Store { get; }
    public string? Warning => _keys.Warning ?? _warning ?? Store.Warning;
    public event Action? Updated;

    public ClipboardController(string? directory, string appDirectory, HotkeyRegistration keys, Action<string> report)
    {
        _keys = keys;
        _report = report;
        // A missing local profile must not cause relative writes in the current directory.
        _file = new SettingsFile(directory, appDirectory);
        Settings = _file.Read(out _warning);
        Store = new HistoryStore(directory == null ? null : Path.Combine(directory, "WorKit.data"),
            _file.Protected ? 5000 : Settings.MaxCount, _file.Protected ? 8192L << 20 : Settings.MaxBytes);
        if (!Store.Available) Settings = Settings with { Recording = false };
        Store.Problem += _report;
        // No persistence callback on startup, so all independent keys are tried.
        _keys.ApplyAsync(Settings.Bindings(Bound)).GetAwaiter().GetResult();
    }

    private bool Bound(int digit) => Store.Slot(digit) != null;
    public string Status(int action) => _keys.Status(action);

    public async Task<string?> SaveAsync(AppSettings value)
    {
        if (value.Recording && !Store.Available) return Store.Warning;
        if (!value.ValidLimits) return "历史条数应为 1～5000，容量应为 1～8192 MiB。";
        if (_busy) return "正在保存，请稍后重试。";
        _busy = true;
        try
        {
            var old = Settings;
            var error = await _keys.ApplyAsync(value.Bindings(Bound), () => Task.Run(() =>
            {
                _file.Write(value);
                if (old.MaxBytes == value.MaxBytes && old.MaxCount == value.MaxCount) return;
                try { Store.SetLimits(value.MaxCount, value.MaxBytes); }
                catch
                {
                    _file.Write(old);
                    throw;
                }
            }));
            if (error != null) return error;
            _warning = null;
            Settings = value;
            Updated?.Invoke();
            return _keys.Warning;
        }
        catch (Exception) { return "保存失败，请检查本地设置和历史目录是否可写、磁盘空间是否足够。"; }
        finally { _busy = false; }
    }

    public void ToggleRecording()
    {
        if (!Store.Available || _file.Protected) { _report(Warning ?? "记录不可用。"); return; }
        if (_busy) { _report("正在保存，请稍后再试。"); return; }
        Settings = Settings with { Recording = !Settings.Recording };
        Updated?.Invoke();
        try { _file.Write(Settings); }
        catch (Exception) { _report("记录开关仅本次运行有效，未能保存设置。"); }
    }

    public async Task<string?> BindAsync(int digit, ClipContent? content)
    {
        if (digit is < 0 or > 9) return "请选择 0 到 9。";
        if (_busy) return "正在保存，请稍后重试。";
        _busy = true;
        try
        {
            var wanted = Settings.Bindings(d => d == digit ? content != null : Bound(d));
            string? error = await _keys.ApplyAsync(wanted, () => Task.Run(() => Store.Bind(digit, content)), digit);
            if (error == null && !_disposed) Updated?.Invoke();
            return error;
        }
        catch (Exception) { return "固定内容未能保存，请检查磁盘空间和本地目录权限。"; }
        finally { _busy = false; }
    }

    public Task<string?> RemoveAsync(Guid id) => EditAsync(() => Store.Remove(id));
    public Task<string?> ClearAsync() => EditAsync(Store.Clear);

    private static async Task<string?> EditAsync(Action action)
    {
        try { await Task.Run(action); return null; }
        catch (Exception) { return "未能更新历史记录，请检查存储目录。"; }
    }

    public void Dispose()
    {
        _disposed = true;
        _keys.Dispose();
        Store.Problem -= _report;
        Store.Dispose();
    }
}
