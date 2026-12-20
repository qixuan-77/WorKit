namespace WorKit;

internal sealed record AiRequest(string SystemPrompt, string Prompt, Bitmap? Image = null,
    string? JsonSchema = null, int MaxTokens = 1536);

internal sealed record AiStatus(bool Available, string Message, bool Busy = false,
    int Percent = -1, bool Installed = false, bool CanCancel = false);

internal sealed class AiException(string message) : Exception(message);

internal interface IAiEngine : IDisposable
{
    bool Loaded { get; }
    Task CheckAsync(CancellationToken token);
    Task LoadAsync(string model, string vision, CancellationToken token);
    Task<string> InferAsync(AiRequest request, CancellationToken token);
    void Unload();
}

// Owned by the tray, not by any individual window. A single lease protects the
// lifetime of both the process and its files, including repair and idle expiry.
internal sealed class AiService : IDisposable
{
    private const string Source = "https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/1cd86afb9a95c410a6038ab3b40d8b578c892266/";
    internal static readonly ModelFile[] Files =
    [
        new("Qwen3VL-4B-Instruct-Q4_K_M.gguf", Source + "Qwen3VL-4B-Instruct-Q4_K_M.gguf",
            2497281664, "66358cb18bb6b3b1b6675aa412c7a88ef01d228f481184d13668e5201c730a0a"),
        new("mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf", Source + "mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf",
            453974304, "30ba2c7dd3127a4561b6cba9d13d0f711c91bdb38742e2f56d73c8cb596bd06d")
    ];
    private readonly ModelStore _store;
    private readonly IAiEngine _engine;
    private readonly SemaphoreSlim _lease = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TimeSpan _idle, _timeout;
    private readonly System.Threading.Timer _timer;
    private volatile CancellationTokenSource? _download;
    private volatile AiStatus _status = Missing;
    private int _requests;
    private static readonly AiStatus Missing = new(false, "请先在设置中下载 AI 模型");
    private static readonly AiStatus Ready = new(true, "已安装 · 可用（本地离线推理）", Installed: true);
    private enum Operation { Startup, Install, Verify, Delete }

    public string ModelName => "Qwen3-VL-4B-Instruct";
    public string ModelVersion => "Q4_K_M + Q8_0 · 1cd86af";
    public long DownloadBytes => Files.Sum(f => f.Bytes);
    public AiStatus Status => _status;
    internal Task Initialization { get; }
    internal bool Loaded => _engine.Loaded;

    public AiService(string? root) : this(new ModelStore(root, Files), new LlamaEngine(),
        TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4)) { }

    internal AiService(ModelStore store, IAiEngine engine, TimeSpan idle, TimeSpan timeout)
    {
        (_store, _engine, _idle, _timeout) = (store, engine, idle, timeout);
        _timer = new(_ => Expire(), null, Timeout.Infinite, Timeout.Infinite);
        Initialization = InspectAsync();
    }

    private async Task InspectAsync()
    {
        try
        {
            if (_store.Installed) await ManageAsync(Operation.Startup).ConfigureAwait(false);
            else if (_store.HasPending) _status = new(false, "模型下载未完成，请在设置中继续下载。", Installed: true);
        }
        catch (Exception) { /* ManageAsync exposes failures in the settings page. */ }
    }

    public Task InstallAsync() => ManageAsync(Operation.Install);
    public Task VerifyAsync() => ManageAsync(Operation.Verify);
    public Task DeleteAsync() => ManageAsync(Operation.Delete);
    public void CancelDownload()
    {
        try { _download?.Cancel(); }
        catch (ObjectDisposedException) { /* Just completed. */ }
    }

    private static AiException Explain(Exception error) => error switch
    {
        AiException ex => ex,
        OutOfMemoryException => new("内存不足，请关闭部分程序后重试。"),
        HttpRequestException => new("模型下载失败，请检查网络连接后重试。"),
        IOException ex when (ex.HResult & 0xffff) is 39 or 112 => new("本地磁盘空间不足，请释放空间后重试。"),
        IOException or UnauthorizedAccessException => new("无法读写模型文件，请检查磁盘空间、文件占用和目录权限。"),
        _ => new("本地 AI 初始化失败，请在设置中检查模型或重新解压程序。")
    };

    private async Task ManageAsync(Operation action)
    {
        if (!_lease.Wait(0)) throw new AiException("模型正在使用，请稍后重试。");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        var token = cancel.Token;
        bool install = action == Operation.Install;
        bool wasReady = Status.Available;
        string downloading = wasReady ? "正在检查更新…" : "正在下载模型…";
        const string checking = "正在校验模型与运行库…";
        try
        {
            if (install) _download = cancel;
            _status = new(false, install ? downloading : action == Operation.Delete ? "正在删除…" : checking,
                true, Installed: _store.Installed, CanCancel: install);
            await Task.Run(async () =>
            {
                _engine.Unload();
                if (action == Operation.Delete)
                {
                    _store.Delete();
                    _status = Missing;
                    return;
                }
                await _engine.CheckAsync(token);
                if (install)
                    await _store.InstallAsync(p => _status = new(false, downloading, true, p, wasReady, true), token);
                _status = new(false, checking, true, Installed: true, CanCancel: install);
                await _store.VerifyAsync(token);
                if (action != Operation.Startup)
                {
                    _status = new(false, "正在测试模型加载…", true, Installed: true, CanCancel: install);
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(_timeout);
                    try { await LoadAsync(limit.Token); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    { throw new AiException("加载模型超时，请检查内存后重试。"); }
                    finally { _engine.Unload(); }
                }
                token.ThrowIfCancellationRequested();
                _status = Ready;
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _status = await StatusAfterCancelAsync(wasReady).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            var error = Explain(ex);
            _status = new(false, error.Message, Installed: _store.Installed || _store.HasPending);
            throw error;
        }
        finally { _download = null; _lease.Release(); }
    }

    private async Task<AiStatus> StatusAfterCancelAsync(bool wasReady)
    {
        bool installed = _store.Installed || _store.HasPending;
        var cancelled = new AiStatus(false, "下载已取消，请在设置中继续下载。", Installed: installed);
        var token = _shutdown.Token;
        if (!wasReady || token.IsCancellationRequested) return cancelled;

        // Keep the lease while rechecking the prior installation. A cancelled
        // repair may have left a same-size file with the wrong digest.
        _status = new(false, "更新已取消，正在校验原模型…", true, Installed: installed);
        try
        {
            await _engine.CheckAsync(token).ConfigureAwait(false);
            await _store.VerifyAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return Ready with { Message = "更新已取消 · 原模型可用" };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return cancelled; }
        catch (Exception ex)
        {
            return new(false, "更新已取消 · " + Explain(ex).Message, Installed: installed);
        }
    }

    private Task LoadAsync(CancellationToken token) =>
        _engine.LoadAsync(_store.PathAt(0), _store.PathAt(1), token);

    public async Task<string> CompleteAsync(AiRequest request, CancellationToken token,
        IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > 4096 ||
            request.MaxTokens is < 1 or > 4096) throw new AiException("请输入有效指令或缩短内容。");
        if (!_status.Available) throw new AiException(_status.Message);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, _shutdown.Token);
        limit.CancelAfter(_timeout);
        var ct = limit.Token;
        bool held = false;
        try
        {
            if (Interlocked.Increment(ref _requests) > 4) throw new AiException("AI 等待队列已满，请稍后再试。");
            progress?.Report("等待本地模型…");
            await _lease.WaitAsync(ct).ConfigureAwait(false);
            held = true;
            if (!_status.Available) throw new AiException(_status.Message);
            return await Task.Run(async () =>
            {
                if (!_engine.Loaded)
                {
                    _status = Ready with { Busy = true, Message = "正在加载模型…" };
                    progress?.Report(_status.Message);
                    try
                    {
                        // Recheck before each cold load, including after an external file change.
                        await _store.VerifyAsync(ct);
                        await _engine.CheckAsync(ct);
                        await LoadAsync(ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        var problem = Explain(ex);
                        _status = new(false, problem.Message, Installed: _store.Installed);
                        throw problem;
                    }
                }
                _status = Ready with { Busy = true, Message = "正在本地推理…" };
                progress?.Report(_status.Message);
                var result = await _engine.InferAsync(request, ct);
                ct.ThrowIfCancellationRequested();
                return result;
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (held) _engine.Unload();
            if (token.IsCancellationRequested || _shutdown.IsCancellationRequested) throw;
            throw new AiException("AI 请求超时，请缩小选区或稍后重试。");
        }
        catch (Exception ex)
        {
            if (held) _engine.Unload();
            throw Explain(ex);
        }
        finally
        {
            Interlocked.Decrement(ref _requests);
            if (held)
            {
                if (_status.Available) _status = Ready;
                if (!_shutdown.IsCancellationRequested)
                    try { _timer.Change(_idle, Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { }
                _lease.Release();
            }
        }
    }

    private void Expire()
    {
        if (!_lease.Wait(0)) return;
        try { _engine.Unload(); }
        finally { _lease.Release(); }
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _timer.Dispose();
        _engine.Dispose();
    }
}
