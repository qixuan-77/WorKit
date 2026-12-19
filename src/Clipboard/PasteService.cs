using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WorKit;

internal sealed class PasteService(ClipboardMonitor monitor, Action<string> problem) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private bool _busy;
    private static readonly Keys[] InterferingKeys =
        [Keys.ControlKey, Keys.ShiftKey, Keys.Menu, Keys.LWin, Keys.RWin, Keys.V, Keys.LButton, Keys.RButton];

    public Func<bool>? PasteHotkeyTaken { get; init; }

    public async Task PasteAsync(PasteTarget? target, ClipContent content, Form? panel)
    {
        if (_busy || _stop.IsCancellationRequested) return;
        _busy = true;
        uint? written = null;
        try
        {
            written = await monitor.WriteAsync(content, _stop.Token);
            if (_stop.IsCancellationRequested) return;
            bool reserved = PasteHotkeyTaken?.Invoke() == true;
            bool restored = !reserved && monitor.Owns(written.Value) && target?.Restore(panel) == true;
            if (panel is { IsDisposed: false }) panel.Close();
            if (restored && await RequestPaste(target!, written.Value)) return;
            if (!_stop.IsCancellationRequested)
                problem(!monitor.Owns(written.Value) ? "剪贴板已变化，已取消自动粘贴，请重新选择。" :
                    reserved ? "内容已复制。Ctrl+V 已绑定 WorKit，请使用目标应用的粘贴菜单或更改快捷键。" :
                    "无法确认原输入位置或发送粘贴请求。请检查目标窗口和内容，必要时手动按 Ctrl+V。");
        }
        catch (Exception)
        {
            if (!_stop.IsCancellationRequested)
                problem(written.HasValue && monitor.Owns(written.Value)
                    ? "内容已复制。请检查目标窗口，必要时手动按 Ctrl+V。"
                    : "无法写入剪贴板，未执行粘贴。请稍后重试。");
        }
        finally { _busy = false; }
    }

    private async Task<bool> RequestPaste(PasteTarget target, uint sequence)
    {
        // Allow the target to process activation before checking its child focus.
        // Do not synthesize releases for keys held by the user.
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 1000)
        {
            await Task.Delay(18, _stop.Token);
            if (_stop.IsCancellationRequested || !monitor.Owns(sequence) ||
                PasteTarget.GetForegroundWindow() != target.Window) return false;
            var actual = PasteTarget.Capture();
            if (actual == null && timer.ElapsedMilliseconds < 180) continue;
            if (actual != target || PasteHotkeyTaken?.Invoke() == true) return false;
            if (KeysHeld()) continue;
            return TrySend(target, PasteTarget.Capture(), monitor.Owns(sequence), KeysHeld(),
                batch => SendInput((uint)batch.Length, batch, Marshal.SizeOf<Input>()));
        }
        return false;
    }

    private static bool KeysHeld() => InterferingKeys.Any(key => GetAsyncKeyState((int)key) < 0);

    // A successful return means only that Windows queued the request. It does
    // not imply the target application accepted or inserted the content.
    internal static bool TrySend(PasteTarget? expected, PasteTarget? actual,
        bool unchanged, bool held, Func<Input[], uint> send)
    {
        if (expected == null || actual != expected || !unchanged || held) return false;
        Input[] batch = [new(Keys.ControlKey), new(Keys.V), new(Keys.V, true), new(Keys.ControlKey, true)];
        uint sent = send(batch);
        // In case of a partial insertion only release the keys we pressed.
        // Never retry a key-down, which could duplicate a paste.
        if (sent == 2) send(batch[2..]);
        else if (sent is 1 or 3) send(batch[3..]);
        return sent == batch.Length;
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _stop.Dispose();
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
        public Input(Keys key, bool up = false) => (Type, Key, Flags) = (1u, (ushort)key, up ? 2u : 0u);
    }

    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
