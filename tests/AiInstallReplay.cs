using System.Net;
using System.Net.Http.Headers;

namespace WorKit;

// Opt-in offline replay. Only the HTTP transport is simulated. The original
// GGUF files are opened read-only and the installer writes to a fresh profile.
internal static class AiInstallReplay
{
    private sealed class Replay(ModelStore source) : HttpMessageHandler
    {
        public readonly Dictionary<ModelFile, long> Offsets = AiService.Files.ToDictionary(f => f, _ => 0L);
        public int Requests { get; private set; }
        private readonly byte[] _buffer = new byte[8 * 1024 * 1024];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var range = request.Headers.Range?.Ranges.Single();
            if (request.Method != HttpMethod.Get || range?.From is not long start || range.To is not long end)
                throw new InvalidDataException("Expected a bounded range request.");
            var file = AiService.Files.Single(f => request.RequestUri!.AbsoluteUri == $"{f.Url}?download=true&part={start}");
            if (Offsets[file] != start || end != Math.Min(start + _buffer.Length, file.Bytes) - 1)
                throw new InvalidDataException($"Non-contiguous or invalid range for {file.Name} at {start}.");
            int length = checked((int)(end - start + 1));
            await using var stream = File.OpenRead(source.PathOf(file));
            stream.Position = start;
            await stream.ReadExactlyAsync(_buffer.AsMemory(0, length), token);
            Offsets[file] = end + 1;
            Requests++;
            // ModelStore consumes and disposes each response before requesting the next range.
            var content = new ByteArrayContent(_buffer, 0, length);
            content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, file.Bytes);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
        }
    }

    private static ModelStore Source(string root, string target)
    {
        var work = new DirectoryInfo(root).Parent?.Parent;
        if (!Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(target) || work?.Name != ".work" ||
            !File.Exists(Path.Combine(work.Parent!.FullName, "src", "WorKit.csproj")) ||
            !Path.GetFullPath(root).Equals(Path.Combine(work.FullName, "ai-verify", "profile"), StringComparison.OrdinalIgnoreCase) ||
            !work.FullName.Equals(new DirectoryInfo(target).Parent?.FullName, StringComparison.OrdinalIgnoreCase) ||
            Path.Exists(target) || work.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Use .work/ai-verify/profile and a new direct child of .work.");

        return new ModelStore(root, AiService.Files);
    }

    // Network opt-in. Reuse the already verified local prefixes, and restrict
    // the real HTTP check to the last MiB of each pinned official file.
    private sealed class LimitedDownload() : DelegatingHandler(new HttpClientHandler { UseCookies = false })
    {
        internal long Received;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var range = request.Headers.Range!.Ranges.Single();
            if (range.From == null || range.To == null || range.To - range.From + 1 != 1048576 ||
                !AiService.Files.Any(file => request.RequestUri!.AbsoluteUri == file.Url + "?download=true&part=" + range.From &&
                    range.To == file.Bytes - 1)) throw new InvalidOperationException("Invalid range");
            var response = await base.SendAsync(request, token);
            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                response.Dispose();
                throw new InvalidOperationException("Expected a partial response");
            }
            Received += 1048576;
            Console.WriteLine($"Official source returned HTTP 206, range {range.From}..{range.To}");
            return response;
        }
    }

    public static async Task<int> ResumeAsync(string root, string target)
    {
        var source = Source(root, target);
        await source.VerifyAsync(default);
        using var transport = new LimitedDownload();
        using var client = new HttpClient(transport);
        var store = new ModelStore(target, AiService.Files, client);
        var buffer = new byte[1048576];
        foreach (var file in AiService.Files)
        {
            string part = store.PathOf(file) + ".part";
            Directory.CreateDirectory(Path.GetDirectoryName(part)!);
            await using var input = File.OpenRead(source.PathOf(file));
            await using var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write);
            while (output.Position < file.Bytes - buffer.Length)
            {
                int size = (int)Math.Min(buffer.Length, file.Bytes - buffer.Length - output.Position);
                await input.ReadExactlyAsync(buffer.AsMemory(0, size));
                await output.WriteAsync(buffer.AsMemory(0, size));
            }
        }
        Console.WriteLine("DEMO verified local prefix of each model file, requesting two final ranges only.");
        try
        {
            await store.InstallAsync(p => Console.WriteLine($"Progress {p}%"), default);
            await store.VerifyAsync(default);
            if (transport.Received != 2097152 || !store.Complete || store.HasPending) return 1;
            Console.WriteLine("PASS model and vision encoder resumed, both SHA-256 checks matched.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Resume failed: {error.GetType().Name}, {error.InnerException?.GetType().Name}");
            return 1;
        }
    }

    public static async Task<int> RunAsync(string root, string target)
    {
        var source = Source(root, target);
        await source.VerifyAsync(default);
        Console.WriteLine("DEMO offline HTTP replay with verified GGUF files. No external requests.");
        using var replay = new Replay(source);
        using var client = new HttpClient(replay);
        var store = new ModelStore(target, AiService.Files, client);
        using var stop = new CancellationTokenSource();
        try
        {
            await store.InstallAsync(p => { if (p >= 1) stop.Cancel(); }, stop.Token);
            throw new Exception("Cancellation was ignored.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        var model = AiService.Files[0];
        long saved = new FileInfo(store.PathOf(model) + ".part").Length;
        if (store.Installed || !store.HasPending || saved <= 0 || saved >= model.Bytes)
            throw new Exception("Invalid partial installation.");
        replay.Offsets[model] = saved;
        List<int> progress = [];
        await store.InstallAsync(progress.Add, default);
        if (!progress.SequenceEqual(Enumerable.Range(0, 101)) || store.HasPending || !store.Complete ||
            replay.Offsets.Any(pair => pair.Value != pair.Key.Bytes))
            throw new Exception("Incomplete files or invalid progress.");
        Console.WriteLine($"PASS cancelled and resumed at {saved} bytes, {replay.Requests} ranges, progress 0..100.");
        await store.VerifyAsync(default);
        foreach (var file in AiService.Files)
            Console.WriteLine($"PASS {file.Name} {file.Bytes} bytes SHA-256 {file.Sha256}");
        int requests = replay.Requests;
        await store.InstallAsync(_ => { }, default);
        if (replay.Requests != requests) throw new Exception("Re-requested installed files.");
        Console.WriteLine("PASS reinstall reused both verified files without a request.");
        return 0;
    }
}
