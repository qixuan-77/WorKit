using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace WorKit;

internal sealed record ModelFile(string Name, string Url, long Bytes, string Sha256);

// Only the application's pinned manifest selects paths and download locations.
// Versions with identical weights share files. A failed upgrade never replaces
// a previous version because its files are in different digest directories.
internal sealed class ModelStore
{
    private static readonly HttpClient Downloads = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private readonly string? _directory;
    private readonly IReadOnlyList<ModelFile> _files;
    private readonly HttpClient _http;
    internal string PathAt(int index) => PathOf(_files[index]);

    public ModelStore(string? root, IReadOnlyList<ModelFile> files, HttpClient? client = null)
    {
        _http = client ?? Downloads;
        _directory = root != null && Path.IsPathFullyQualified(root) ? Path.Combine(root, "AI") : null;
        if (files.Count == 0 || files.Any(f => f.Bytes <= 0 || f.Sha256.Length != 64 ||
            !f.Sha256.All(char.IsAsciiHexDigit) || !f.Name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ||
            f.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !Uri.TryCreate(f.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("AI 模型清单无效。", nameof(files));
        _files = files.ToArray();
    }

    public string PathOf(ModelFile file)
    {
        if (_directory == null) throw new AiException("无法访问本地模型目录，请检查 Windows 用户配置。");
        if (!_files.Contains(file)) throw new ArgumentException("此文件不属于当前模型。", nameof(file));
        return Path.Combine(_directory, file.Sha256.ToUpperInvariant(), file.Name);
    }

    public bool Installed => _directory != null && _files.Any(f => File.Exists(PathOf(f)));
    public bool HasPending => _directory != null && _files.Any(f => File.Exists(PathOf(f) + ".part"));
    // Size is only a quick presence check. Never use it in place of VerifyAsync.
    public bool Complete => _directory != null && _files.All(f => Length(PathOf(f)) == f.Bytes);

    private static long Length(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? file.Length : 0;
    }

    private static async Task<bool> MatchesAsync(string path, ModelFile file, CancellationToken token)
    {
        if (Length(path) != file.Bytes) return false;
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            256 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var digest = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
        return Convert.ToHexString(digest).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    public async Task VerifyAsync(CancellationToken token)
    {
        foreach (var file in _files)
        {
            token.ThrowIfCancellationRequested();
            EnsureLocalFiles(PathOf(file));
            if (!await MatchesAsync(PathOf(file), file, token).ConfigureAwait(false))
                throw new AiException("模型缺失、损坏或版本不兼容，请在设置中重新下载。");
        }
    }

    public async Task InstallAsync(Action<int> progress, CancellationToken token)
    {
        long total = _files.Sum(f => f.Bytes), done = 0;
        int last = -1;
        void Report(long bytes)
        {
            int percent = (int)((done + bytes) * 100 / total);
            if (last != percent) progress(last = percent);
        }
        token.ThrowIfCancellationRequested();
        Report(0);
        var missing = new List<ModelFile>();
        long needed = 0;
        foreach (var file in _files)
        {
            token.ThrowIfCancellationRequested();
            string target = PathOf(file);
            EnsureLocalFiles(target);
            if (await MatchesAsync(target, file, token).ConfigureAwait(false))
            {
                done += file.Bytes;
                Report(0);
                continue;
            }
            missing.Add(file);
            long existing = Length(target + ".part");
            needed += existing > file.Bytes ? file.Bytes : file.Bytes - existing;
        }
        if (needed > 0) CheckSpace(_directory!, needed);
        foreach (var file in missing)
        {
            token.ThrowIfCancellationRequested();
            string target = PathOf(file), part = target + ".part";
            EnsureLocalFiles(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            long offset = Length(part);
            if (offset > file.Bytes) { File.Delete(part); offset = 0; }
            Report(offset);
            while (offset < file.Bytes)
            {
                token.ThrowIfCancellationRequested();
                offset = await DownloadAsync(file, part, offset, Report, token).ConfigureAwait(false);
            }
            if (!await MatchesAsync(part, file, token).ConfigureAwait(false))
            {
                File.Delete(part);
                throw new AiException("下载的模型未通过 SHA-256 校验，请重试。");
            }
            token.ThrowIfCancellationRequested();
            File.Move(part, target, overwrite: true);
            done += file.Bytes;
            Report(0);
        }
    }

    private static void CheckSpace(string path, long bytes)
    {
        if (new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace < bytes)
            throw new AiException("本地磁盘空间不足，请释放空间后重试。");
    }

    private async Task<long> DownloadAsync(ModelFile file, string path, long offset, Action<long> report,
        CancellationToken token)
    {
        // Some CDNs sign each range separately. Distinguish the resolver URLs
        // so a cached redirect cannot return the previous part's signed URL.
        const int chunk = 8 * 1024 * 1024;
        string url = file.Url;
        if (file.Bytes > chunk)
            url += (url.Contains('?') ? "&" : "?download=true&") + $"part={offset}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (offset != 0 || file.Bytes > chunk)
            request.Headers.Range = new RangeHeaderValue(offset, Math.Min(offset + chunk, file.Bytes) - 1);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        var timeout = TimeSpan.FromSeconds(90);
        idle.CancelAfter(timeout);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                idle.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long end = file.Bytes;
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                if (range?.From != offset || range.Length != file.Bytes || range.To is not long to || to >= file.Bytes)
                    throw new AiException("下载源返回了错误的文件分段，请重试。");
                end = to + 1;
            }
            else if (response.StatusCode == HttpStatusCode.OK)
                offset = 0; // A server without range support has returned the complete file.
            else throw new AiException("模型下载源暂时不可用，请稍后重试。");
            if (response.Content.Headers.ContentLength is long length && length != end - offset)
                throw new AiException("下载源的模型大小与本版本不符，请检查软件更新。");
            CheckSpace(path, file.Bytes - Length(path));

            await using var source = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
            await using var output = new FileStream(path, offset == 0 ? FileMode.Create : FileMode.Append,
                FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
            if (output.Length != offset) throw new AiException("下载文件已被更改，请重试。");
            byte[] bytes = new byte[256 * 1024];
            while (offset < end)
            {
                idle.CancelAfter(timeout);
                int read = await source.ReadAsync(bytes.AsMemory(0, (int)Math.Min(bytes.Length, end - offset)),
                    idle.Token).ConfigureAwait(false);
                if (read == 0) throw new AiException("模型下载中断，点击重试可继续下载。");
                await output.WriteAsync(bytes.AsMemory(0, read), token).ConfigureAwait(false);
                offset += read;
                report(offset);
            }
            return offset;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new AiException("模型下载超时，请检查网络后重试。");
        }
    }

    // Do not traverse directory junctions or symbolic links on writes/removal.
    private void EnsureLocalFiles(string target)
    {
        foreach (string path in new[] { _directory!, Path.GetDirectoryName(target)!, target, target + ".part" })
            if ((Directory.Exists(path) || File.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new AiException("模型路径包含链接，无法安全修改。请检查本地模型目录。");
    }

    public void Delete()
    {
        foreach (var file in _files)
        {
            string target = PathOf(file);
            EnsureLocalFiles(target);
            if (File.Exists(target)) File.Delete(target);
            if (File.Exists(target + ".part")) File.Delete(target + ".part");
        }
    }
}
