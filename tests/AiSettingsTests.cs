using System.Drawing.Imaging;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace WorKit;

internal static class AiSettingsTests
{
    private sealed class DemoHost : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => throw new Exception("Unexpected request");
        public TaskCompletionSource? Hold;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Hold is { } started)
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return Respond(request);
        }
    }

    private sealed class DemoEngine : IAiEngine
    {
        public bool Loaded { get; private set; }
        public bool Compatible = true;
        public Task CheckAsync(CancellationToken token) => Task.CompletedTask;
        public Task LoadAsync(string model, string vision, CancellationToken token)
        {
            if (!Compatible) throw new AiException("DEMO 不兼容");
            Loaded = true;
            return Task.CompletedTask;
        }
        public Task<string> InferAsync(AiRequest request, CancellationToken token) =>
            throw new Exception("Model management must not submit a request");
        public void Unload() => Loaded = false;
        public void Dispose() => Unload();
    }

    public static void Run()
    {
        string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,
            $"demo-settings-{Guid.NewGuid():N}")).FullName;
        Task.Run(() => DownloadsAsync(root)).GetAwaiter().GetResult();
        var settings = new SettingsFile(root, root);
        Check(settings.Read(out _).AiPin, "Fresh install default");
        File.WriteAllText(Path.Combine(root, "WorKit.settings.json"), """
            {"Version":1,"Capture":"Ctrl+F6","History":"Shift+F8","Recording":false,
             "MaxCount":324,"MaxMiB":302,"Position":"Left"}
            """);
        var migrated = settings.Read(out var warning);
        Check(warning == null && migrated == new AppSettings(new(Keys.Control | Keys.F6),
            new(Keys.Shift | Keys.F8), false, 324, 302, PanelPosition.Left, true), "Settings migration");
        using var controller = new ClipboardController(root, root, new HotkeyRegistration(new ShellTests.FakeHotkeys()),
            _ => throw new Exception("DEMO settings warning"));
        using var ai = new AiService(root);
        using var form = new ShortcutForm(controller, ai);
        form.SelectPage(3);
        CreateHandles(form);
        form.PerformLayout();
        Application.DoEvents();
        var page = form.Controls.OfType<Panel>().Single(p => p.Controls.OfType<CheckBox>()
            .Any(c => c.Text == "AI 生成图片后自动显示浮窗"));
        var pin = page.Controls.OfType<CheckBox>().Single();
        Check(pin.Checked && !ai.Status.Available && !ai.Status.Installed && !ai.Status.Busy,
            "Offline AI page state");
        var actions = page.Controls.OfType<ActionButton>().ToDictionary(b => b.Text);
        Check(actions["下载模型"].Enabled && !actions["检查完整性"].Enabled && !actions["删除模型"].Enabled,
            "Only download may start in an empty profile");
        Check(page.Controls.Cast<Control>().All(control => page.ClientRectangle.Contains(control.Bounds)),
            "AI settings overflow");
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        string path = Path.Combine(root, "ai-settings.png");
        bitmap.Save(path, ImageFormat.Png);
        Console.WriteLine($"DEMO AI settings: {path}");

        pin.Checked = false;
        var save = form.SaveAsync();
        long until = Environment.TickCount64 + 6000;
        while (!save.IsCompleted && Environment.TickCount64 < until)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        Check(save.IsCompletedSuccessfully && controller.Settings == (migrated with { AiPin = false }) &&
            new SettingsFile(root, root).Read(out warning) == controller.Settings && warning == null,
            "Save AI setting without losing shortcuts or history settings");
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "WorKit.settings.json")));
        var legacy = document.RootElement;
        Check(legacy.GetProperty("Version").GetInt32() == 1 &&
            legacy.GetProperty("Capture").GetString() == "Ctrl+F6" && legacy.GetProperty("History").GetString() == "Shift+F8" &&
            !legacy.GetProperty("Recording").GetBoolean() && legacy.GetProperty("MaxCount").GetInt32() == 324 &&
            legacy.GetProperty("MaxMiB").GetInt32() == 302 && legacy.GetProperty("Position").GetString() == "Left",
            "Version 1 fields changed");
    }

    private static void CreateHandles(Control control)
    {
        _ = control.Handle;
        foreach (Control child in control.Controls) CreateHandles(child);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task ThrowsAsync<T>(Func<Task> operation) where T : Exception
    {
        try { await operation(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static async Task DownloadsAsync(string root)
    {
        static ModelFile Demo(string name, byte[] data) => new(name, "https://demo.invalid/" + name, data.Length,
            Convert.ToHexString(SHA256.HashData(data)));
        static HttpResponseMessage Body(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        byte[] weights = new byte[1024 * 1024], encoder = [10, 20, 30, 40];
        new Random(42).NextBytes(weights);
        var model = Demo("model.gguf", weights);
        var projector = Demo("vision.gguf", encoder);
        using var host = new DemoHost();
        using var client = new HttpClient(host);
        var store = new ModelStore(root, [model, projector], client);
        Check(!store.Installed && !store.Complete && !store.HasPending, "Empty store");
        await ThrowsAsync<AiException>(() => store.VerifyAsync(default));
        host.Respond = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        await ThrowsAsync<HttpRequestException>(() => store.InstallAsync(_ => { }, default));
        Check(!store.Installed, "Network failure marked as installed");
        using var cancel = new CancellationTokenSource();
        host.Respond = _ => Body(weights);
        await ThrowsAsync<OperationCanceledException>(() => store.InstallAsync(p =>
        {
            if (p > 0 && p < 100) cancel.Cancel();
        }, cancel.Token));
        Check(store.HasPending && !store.Installed, "Download cancellation");
        long resumed = 0;
        host.Respond = request =>
        {
            if (request.RequestUri!.AbsoluteUri == projector.Url) return Body([4, 3, 2, 1]); // Wrong digest
            resumed = request.Headers.Range!.Ranges.Single().From!.Value;
            var response = Body(weights[(int)resumed..]);
            response.StatusCode = HttpStatusCode.PartialContent;
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(resumed, weights.Length - 1, weights.Length);
            return response;
        };
        await ThrowsAsync<AiException>(() => store.InstallAsync(_ => { }, default));
        Check(resumed is > 0 && resumed < weights.Length && store.Installed && !store.Complete && !store.HasPending,
            "Range recovery or digest mismatch");
        host.Respond = request => request.RequestUri!.AbsoluteUri == projector.Url ? Body(encoder) :
            throw new Exception("Verified weights downloaded twice");
        List<int> progress = [];
        await store.InstallAsync(progress.Add, default);
        Check(store.Complete && progress[0] == 0 && progress[^1] == 100 && progress.SequenceEqual(progress.Order()),
            "Download progress");
        await store.VerifyAsync(default);
        File.WriteAllBytes(store.PathOf(projector), [1, 1, 1, 1]);
        await ThrowsAsync<AiException>(() => store.VerifyAsync(default));
        await store.InstallAsync(_ => { }, default);
        await store.VerifyAsync(default);

        var next = Demo("vision.gguf", [5, 5, 5, 5]);
        var update = new ModelStore(root, [model, next], client);
        await ThrowsAsync<AiException>(() => update.InstallAsync(_ => { }, default));
        await store.VerifyAsync(default); // Failed update cannot displace the working encoder.
        host.Respond = _ => Body([5, 5, 5, 5]);
        await update.InstallAsync(_ => { }, default);
        await update.VerifyAsync(default);
        await store.VerifyAsync(default);
        update.Delete();
        Check(!update.Installed && !update.HasPending && File.Exists(store.PathOf(projector)),
            "Delete only the current manifest");
        store.Delete();
        Check(!store.Installed && !store.Complete, "Delete");

        var engine = new DemoEngine();
        using (var service = new AiService(store, engine, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5)))
        {
            await service.Initialization;
            host.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var installing = service.InstallAsync();
            await host.Hold.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(service.Status is { Busy: true, CanCancel: true, Available: false, Percent: 0 }, "Installing state");
            await ThrowsAsync<AiException>(service.DeleteAsync);
            service.CancelDownload();
            await ThrowsAsync<OperationCanceledException>(() => installing);
            Check(!service.Status.Available && !service.Status.Busy && service.Status.Message.Contains("取消"),
                "Cancelled state");
            host.Hold = null;
            host.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
            await ThrowsAsync<AiException>(service.InstallAsync);
            Check(!service.Status.Available && !service.Status.Busy, "Failed state");
            host.Respond = request => Body(request.RequestUri!.AbsoluteUri == projector.Url ? encoder : weights);
            engine.Compatible = false;
            await ThrowsAsync<AiException>(service.InstallAsync);
            Check(!service.Status.Available && service.Status.Installed, "Incompatible state");
            engine.Compatible = true;
            host.Respond = _ => throw new Exception("Working files requested twice");
            await service.InstallAsync();
            Check(service.Status.Available && !service.Loaded, "Installed state");
            File.WriteAllBytes(store.PathOf(projector), [0, 0, 0, 0]);
            await ThrowsAsync<AiException>(service.VerifyAsync);
            Check(service.Status.Installed && !service.Status.Available, "Damaged model still available");
            host.Respond = request => request.RequestUri!.AbsoluteUri == projector.Url ? Body(encoder) :
                throw new Exception("Unchanged weights downloaded during repair");
            await service.InstallAsync();
            Check(service.Status.Available, "Repaired model not available");
            await service.DeleteAsync();
            Check(!service.Status.Available && !service.Status.Installed && !store.Complete, "Removed state");
        }

        byte[] large = new byte[9 * 1024 * 1024];
        var largeFile = Demo("large.gguf", large);
        var segmented = new ModelStore(root, [largeFile], client);
        host.Respond = _ => new HttpResponseMessage(HttpStatusCode.PartialContent)
            { Content = new ByteArrayContent(large) };
        await ThrowsAsync<AiException>(() => segmented.InstallAsync(_ => { }, default));
        Check(!segmented.Installed && !segmented.HasPending, "Invalid Content-Range accepted");
        int requests = 0;
        long expectedOffset = 0;
        host.Respond = request =>
        {
            var range = request.Headers.Range!.Ranges.Single();
            Check(range.From == expectedOffset && range.To < large.Length,
                "Invalid chunk request");
            Check(request.RequestUri!.Query == $"?download=true&part={expectedOffset}", "Reused chunk URL");
            long end = range.To!.Value;
            requests++;
            var response = Body(large[(int)expectedOffset..(int)(end + 1)]);
            response.StatusCode = HttpStatusCode.PartialContent;
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(expectedOffset, end, large.Length);
            expectedOffset = end + 1;
            return response;
        };
        await segmented.InstallAsync(_ => { }, default);
        Check(requests == 2 && expectedOffset == large.Length, "Unexpected chunk boundaries");
        await segmented.VerifyAsync(default);
        segmented.Delete();
        Console.WriteLine("DEMO model store: HTTP error, cancel, resume, retry, SHA-256, update and delete");
    }
}
