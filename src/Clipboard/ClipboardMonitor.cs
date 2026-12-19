using System.Runtime.InteropServices;

namespace WorKit;

// Sequence zero means we lack clipboard access. Capture the starting sequence
// on every resume so a queued notification cannot expose older clipboard data.
internal sealed class ClipboardSession(uint baseline)
{
    private uint _last = baseline;
    public bool Advance(uint sequence)
    {
        if (sequence == 0 || sequence == _last) return false;
        _last = sequence;
        return true;
    }
}

internal sealed class ClipboardMonitor : NativeWindow, IDisposable
{
    private readonly ClipboardFormats _formats = ClipboardFormats.Register();
    private readonly Action<ClipContent> _record;
    private readonly Action<string> _problem;
    private readonly bool _registered;
    private readonly nint _writer;
    private readonly object _gate = new();
    private volatile ClipboardSession? _session;
    private uint _pending;
    private bool _reading;
    private readonly Queue<ClipboardSnapshot> _queue = new();
    private long _queuedBytes;
    private Task? _drain;
    private bool _disposed;

    public ClipboardMonitor(Action<ClipContent> record, Action<string> problem, bool enabled)
    {
        _record = record;
        _problem = problem;
        // HWND_MESSAGE receives notifications without a visible or focusable UI.
        CreateHandle(new CreateParams { Parent = (nint)(-3) });
        _writer = Handle;
        _registered = _formats.CanRecord && AddClipboardFormatListener(Handle);
        Enabled = enabled;
    }

    public bool Enabled
    {
        get => _session != null;
        set
        {
            if (_disposed || value == Enabled) return;
            if (value && !_registered)
            {
                _problem("无法注册系统剪贴板监听，记录已暂停。请重新启动 WorKit。");
                return;
            }
            lock (_gate)
            {
                _session = value ? new ClipboardSession(ClipboardNative.GetClipboardSequenceNumber()) : null;
                _pending = 0;
                _queue.Clear();
                _queuedBytes = 0;
            }
        }
    }

    internal Task<uint> WriteAsync(ClipContent content, CancellationToken cancellation)
    {
        var before = ClipboardNative.GetClipboardSequenceNumber();
        return Task.Run(() => ClipboardNative.Write(_formats, _writer, content, before, cancellation), cancellation);
    }

    internal bool Owns(uint sequence) => !_disposed && sequence != 0 &&
        ClipboardNative.GetClipboardOwner() == _writer && ClipboardNative.GetClipboardSequenceNumber() == sequence;

    protected override void WndProc(ref Message m)
    {
        const int ClipboardUpdate = 0x031D;
        if (m.Msg != ClipboardUpdate)
        {
            base.WndProc(ref m);
            return;
        }
        if (_session == null || _disposed) return;
        uint sequence = ClipboardNative.GetClipboardSequenceNumber();
        lock (_gate)
        {
            if (_session?.Advance(sequence) != true) return;
            _pending = sequence;
            if (_reading) return;
            _reading = true;
            _ = Task.Run(ReadPending);
        }
    }

    private void ReadPending()
    {
        while (true)
        {
            ClipboardSession session;
            uint sequence;
            lock (_gate)
            {
                if (_pending == 0 || _session == null)
                {
                    _reading = false;
                    return;
                }
                (sequence, session) = (_pending, _session);
                _pending = 0;
            }
            try
            {
                // OLE notifies between SetClipboard and FlushClipboard. Opening
                // immediately can starve the writer while it renders delayed data.
                // Yield one Windows timer interval, then recheck the sequence.
                Thread.Sleep(16);
                var item = ClipboardNative.Read(_formats, _writer, sequence, () => _session == session);
                if (item == null) continue;
                lock (_gate)
                {
                    if (_session != session) continue;
                    // A slow codec or disk must not produce an unlimited backlog.
                    if (_queue.Count < 64 && _queuedBytes + item.Data.Length <= 2L * ClipContent.MaxBytes + 2)
                    {
                        _queue.Enqueue(item);
                        _queuedBytes += item.Data.Length;
                        _drain ??= Task.Run(Drain);
                        continue;
                    }
                }
                _problem("复制过快，待保存内容已达上限，已跳过本条。");
            }
            catch (Exception)
            {
                if (_session == session) _problem("剪贴板正忙或数据过大，已跳过本条。");
            }
        }
    }

    private void Drain()
    {
        while (true)
        {
            ClipboardSession session;
            ClipboardSnapshot item;
            lock (_gate)
            {
                if (_session == null || !_queue.TryDequeue(out var next))
                {
                    _drain = null;
                    return;
                }
                session = _session;
                item = next;
                _queuedBytes -= item.Data.Length;
            }
            try
            {
                var content = item.Decode();
                if (content != null && _session == session) _record(content);
            }
            catch (Exception)
            {
                if (_session == session) _problem("无法解析或保存本条内容，请检查数据格式、大小和可用空间。");
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_registered) RemoveClipboardFormatListener(Handle);
        // Let already copied snapshots finish. A third party doing delayed
        // rendering can stall GetClipboardData, so never wait on that thread.
        Task? drain;
        lock (_gate) drain = _drain;
        drain?.Wait(TimeSpan.FromSeconds(2));
        lock (_gate)
        {
            _session = null;
            _queue.Clear();
            _pending = 0;
        }
        DestroyHandle();
    }

    [DllImport("user32")] private static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32")] private static extern bool RemoveClipboardFormatListener(nint hwnd);
}
