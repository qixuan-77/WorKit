using System.Security.Cryptography;

namespace WorKit;

internal static class AiServiceTests
{
    private sealed class DemoEngine : IAiEngine
    {
        internal int Loads, Active, Maximum;
        internal Action? Checking, Loading;
        public bool Loaded { get; private set; }
        public Task CheckAsync(CancellationToken token)
        {
            Checking?.Invoke();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
        public Task LoadAsync(string model, string vision, CancellationToken token)
        {
            Loading?.Invoke();
            token.ThrowIfCancellationRequested();
            if (Loaded || !File.Exists(model) || !File.Exists(vision)) throw new Exception("Duplicate or missing model");
            Loads++;
            Loaded = true;
            return Task.CompletedTask;
        }

        public async Task<string> InferAsync(AiRequest request, CancellationToken token)
        {
            Maximum = Math.Max(++Active, Maximum);
            try
            {
                await Task.Delay(request.Prompt == "hold" ? Timeout.Infinite : 20, token);
                return request.SystemPrompt + "/" + request.Prompt;
            }
            finally { Interlocked.Decrement(ref Active); }
        }

        public void Unload() => Loaded = false;
        public void Dispose() => Unload();
    }

    private sealed class RepairHost : HttpMessageHandler
    {
        internal Action? OnRepair;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            OnRepair?.Invoke();
            token.ThrowIfCancellationRequested();
            throw new Exception("Expected repair to be cancelled");
        }
    }

    public static void Run() => Task.Run(CheckAsync).GetAwaiter().GetResult();

    private static async Task Throws<T>(Task operation) where T : Exception
    {
        try { await operation; } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static async Task CheckAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, $"ai-demo-{Guid.NewGuid():N}");
        var files = new[] { "text", "image" }.Select(s => new ModelFile(s + ".gguf", "https://demo.invalid/" + s,
            3, Convert.ToHexString(SHA256.HashData(new byte[3])))).ToArray();
        var host = new RepairHost();
        using var client = new HttpClient(host);
        var store = new ModelStore(root, files, client);
        foreach (var f in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(store.PathOf(f))!);
            File.WriteAllBytes(store.PathOf(f), new byte[3]);
        }

        var engine = new DemoEngine();
        using var ai = new AiService(store, engine, TimeSpan.FromMilliseconds(120), TimeSpan.FromSeconds(1));
        await ai.Initialization;
        if (!ai.Status.Available || engine.Loads != 0) throw new Exception("Startup loaded weights");
        var calls = await Task.WhenAll(ai.CompleteAsync(new("business A", "alpha"), default),
            ai.CompleteAsync(new("business B", "beta"), default));
        if (!calls.SequenceEqual(["business A/alpha", "business B/beta"]) || engine.Loads != 1 || engine.Maximum != 1)
            throw new Exception("Request isolation");
        using var stop = new CancellationTokenSource();
        var running = ai.CompleteAsync(new("busy", "hold"), stop.Token);
        await Throws<AiException>(ai.DeleteAsync());
        using var queued = new CancellationTokenSource();
        var wait = ai.CompleteAsync(new("queued", "cancel"), queued.Token);
        queued.Cancel();
        await Throws<OperationCanceledException>(wait);
        stop.Cancel();
        await Throws<OperationCanceledException>(running);
        if (ai.Loaded || engine.Active != 0) throw new Exception("Cancelled service leaked");
        await Throws<AiException>(ai.CompleteAsync(new("timeout", "hold"), default));
        await ai.CompleteAsync(new("again", "hello"), default);
        if (!ai.Loaded || !SpinWait.SpinUntil(() => !ai.Loaded, 3000)) throw new Exception("Idle expiry");
        File.WriteAllBytes(store.PathAt(1), [1, 2, 3]);
        await Throws<AiException>(ai.CompleteAsync(new("corrupt", "bad"), default));
        if (ai.Status.Available || ai.Loaded) throw new Exception("Corrupt file used");
        File.WriteAllBytes(store.PathAt(1), new byte[3]);
        await ai.VerifyAsync();
        engine.Loading = ai.CancelDownload;
        await Throws<OperationCanceledException>(ai.InstallAsync());
        engine.Loading = null;
        if (!ai.Status.Available || ai.Status.Busy || ai.Loaded || !ai.Status.Message.Contains("取消"))
            throw new Exception("Cancelled update lost a verified model");

        // Same length, wrong digest. Cancel when the repair requests replacement bytes.
        File.WriteAllBytes(store.PathAt(1), [3, 2, 1]);
        host.OnRepair = ai.CancelDownload;
        await Throws<OperationCanceledException>(ai.InstallAsync());
        if (ai.Status.Available || ai.Status.Busy || !ai.Status.Installed || ai.Loaded ||
            !ai.Status.Message.Contains("损坏"))
            throw new Exception("Cancelled repair marked a damaged model ready");
        File.WriteAllBytes(store.PathAt(1), new byte[3]);
        await ai.VerifyAsync();

        var last = ai.CompleteAsync(new("exit", "hold"), default);
        ai.Dispose();
        await Throws<OperationCanceledException>(last);
        if (ai.Loaded || engine.Active != 0) throw new Exception("Shutdown leaked");

        var restart = new DemoEngine();
        using var exiting = new AiService(store, restart, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5));
        await exiting.Initialization;
        restart.Loading = () =>
        {
            restart.Checking = exiting.Dispose;
            exiting.CancelDownload();
        };
        await Throws<OperationCanceledException>(exiting.InstallAsync());
        if (exiting.Status.Available || exiting.Status.Busy || exiting.Loaded)
            throw new Exception("Shutdown during cancelled update restored readiness");
        Console.WriteLine("DEMO synthetic GGUF + test double: startup, serialization, cancellation, idle, corruption, cancelled update and repair, exit");
    }
}
