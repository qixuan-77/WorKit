using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace WorKit;

internal sealed class LlamaEngine : IAiEngine
{
    private static readonly string DirectoryPath = Path.Combine(AppContext.BaseDirectory, "inference");
    private readonly object _gate = new();
    private Process? _server;
    private SafeFileHandle? _job;
    private HttpClient? _client;
    private bool _disposed;
    public bool Loaded { get { lock (_gate) return _server is { HasExited: false }; } }
    internal int? ProcessId { get { lock (_gate) return _server?.Id; } }

    public async Task CheckAsync(CancellationToken token)
    {
        const string message = "AI 运行库缺失或损坏，请重新完整解压 WorKit。";
        try
        {
            using var manifest = new StreamReader(typeof(LlamaEngine).Assembly.GetManifestResourceStream("WorKit.AiRuntime")!);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (manifest.ReadLine() is { } line)
            {
                string name = line[66..];
                names.Add(name);
                using var stream = File.OpenRead(Path.Combine(DirectoryPath, name));
                if (Convert.ToHexString(await SHA256.HashDataAsync(stream, token)) != line[..64])
                    throw new AiException(message);
            }
            // ggml discovers backends in its own directory, so reject extras as well.
            if (Directory.EnumerateFiles(DirectoryPath).Any(p => !names.Contains(Path.GetFileName(p))))
                throw new AiException(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new AiException(message); }
    }

    public async Task LoadAsync(string model, string vision, CancellationToken token)
    {
        Unload();
        token.ThrowIfCancellationRequested();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string alias = Guid.NewGuid().ToString("N");
        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var start = new ProcessStartInfo(Path.Combine(DirectoryPath, "llama-server.exe"))
        {
            WorkingDirectory = DirectoryPath, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (string variable in start.Environment.Keys.ToArray())
            if (variable.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase) ||
                variable.StartsWith("GGML_", StringComparison.OrdinalIgnoreCase))
                start.Environment.Remove(variable);
        start.Environment["LLAMA_API_KEY"] = key;
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        foreach (string arg in new[] {
            "-m", model, "--mmproj", vision, "--offline", "--host", "127.0.0.1", "--port", port.ToString(),
            "--alias", alias, "--no-ui", "--no-agent", "--no-slots", "--log-disable", "--no-cache-prompt",
            "--cache-ram", "0", "--parallel", "1", "-c", "6144", "-t", threads.ToString(),
            "-tb", threads.ToString(), "--image-max-tokens", "1280", "--no-warmup", "-ngl", "0" })
            start.ArgumentList.Add(arg);

        var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 2 << 20
        };
        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _client = client;
                _job = CreateJobObject(0, null);
                // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64. KILL_ON_JOB_CLOSE
                // covers crashes and forcible termination of the parent too.
                var limits = new byte[144];
                BitConverter.GetBytes(0x2000U).CopyTo(limits, 16);
                if (_job.IsInvalid || !SetInformationJobObject(_job, 9, limits, limits.Length))
                    throw new AiException("无法创建受控推理进程，请检查系统权限。");
                listener.Stop();
                _server = Process.Start(start) ?? throw new AiException("无法启动模型运行库。");
                if (!AssignProcessToJobObject(_job, _server.Handle))
                    throw new AiException("无法管理推理进程，请检查系统权限。");
                _server.BeginOutputReadLine();
                _server.BeginErrorReadLine();
            }
            while (Loaded)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var response = await client.GetAsync("v1/models", token);
                    if (response.IsSuccessStatusCode)
                    {
                        var models = await response.Content.ReadFromJsonAsync<JsonElement>(token);
                        if (models.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("id").GetString() == alias))
                            return;
                        throw new AiException("本地模型身份不匹配，请重试。");
                    }
                    if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
                        throw new AiException("无法验证本地模型服务，请检查版本。");
                }
                catch (HttpRequestException) { /* The process is still starting. */ }
                await Task.Delay(150, token);
            }
            throw new AiException("模型加载失败，请检查内存、CPU 和运行库兼容性。");
        }
        catch
        {
            Unload();
            client.Dispose();
            throw;
        }
    }

    private static string DataUrl(Bitmap image)
    {
        using var png = new MemoryStream();
        double ratio = Math.Min(1, Math.Min(2048d / Math.Max(image.Width, image.Height),
            Math.Sqrt(1200000d / image.Width / image.Height)));
        if (ratio >= 1) image.Save(png, ImageFormat.Png);
        else
        {
            using var reduced = new Bitmap(Math.Max(1, (int)(image.Width * ratio)), Math.Max(1, (int)(image.Height * ratio)));
            using (var graphics = Graphics.FromImage(reduced))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(image, new Rectangle(Point.Empty, reduced.Size));
            }
            reduced.Save(png, ImageFormat.Png);
        }
        return "data:image/png;base64," + Convert.ToBase64String(png.GetBuffer(), 0, (int)png.Length);
    }

    public async Task<string> InferAsync(AiRequest request, CancellationToken token)
    {
        HttpClient client;
        lock (_gate) client = _client ?? throw new AiException("模型已卸载，请重试。");
        var content = new List<object>();
        if (request.Image != null)
            content.Add(new { type = "image_url", image_url = new { url = DataUrl(request.Image) } });
        content.Add(new { type = "text", text = request.Prompt });
        var body = new Dictionary<string, object>
        {
            ["messages"] = new object[] { new { role = "system", content = request.SystemPrompt },
                new { role = "user", content } },
            ["temperature"] = 0, ["max_tokens"] = request.MaxTokens, ["cache_prompt"] = false
        };
        if (request.JsonSchema != null)
            body["response_format"] = new { type = "json_schema", json_schema = new
                { name = "result", strict = true, schema = JsonSerializer.Deserialize<JsonElement>(request.JsonSchema) } };
        try
        {
            using var response = await client.PostAsJsonAsync("v1/chat/completions", body, token);
            if (!response.IsSuccessStatusCode)
                throw new AiException($"模型未能处理本次输入（{(int)response.StatusCode}），请缩小选区或简化指令。");
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(token);
            var choice = result.GetProperty("choices")[0];
            if (choice.GetProperty("finish_reason").GetString() != "stop")
                throw new AiException("输出不完整，请减少内容或缩小选区。");
            var answer = choice.GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(answer)) throw new AiException("无法理解截图或要求，请重试。");
            if (request.JsonSchema != null) JsonDocument.Parse(answer).Dispose();
            return answer;
        }
        catch (HttpRequestException) { throw new AiException("本地推理中断，请检查可用内存后重试。"); }
        catch (JsonException) { throw new AiException("模型输出格式无效，请简化要求后重试。"); }
    }

    public void Unload()
    {
        lock (_gate)
        {
            _client?.Dispose();
            _client = null;
            _job?.Dispose();
            _job = null;
            if (_server == null) return;
            try
            {
                if (!_server.HasExited) _server.Kill();
                _server.WaitForExit(2000);
            }
            catch (Exception) { /* Closing the job also releases the process tree. */ }
            finally { _server.Dispose(); _server = null; }
        }
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Unload();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObject(nint attributes, string? name);
    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, byte[] data, int size);
    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, nint process);
}
