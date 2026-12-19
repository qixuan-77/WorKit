using System.Security.Cryptography;
using static WorKit.HistoryFiles;

namespace WorKit;

internal sealed class HistoryStore : IDisposable
{
    private const string ReadFailure = "无法读取此条内容，文件可能已损坏或无法解密。";
    private const string WriteFailure = "剪贴板数据保存失败，请检查当前用户、目录权限和可用空间。";
    private const string CleanupFailure = "部分加密文件暂时无法清理，下次启动时将重试。";
    private readonly HistoryFiles _files;
    private readonly object _writer = new();
    private readonly OrderedDictionary<Guid, byte[]?> _thumbnails = [];
    private readonly HashSet<Guid> _damaged = [];
    private volatile Catalog _catalog = Catalog.Empty;
    private int _maxCount;
    private long _maxBytes;
    private bool _unavailable;
    private volatile bool _disposed;

    public IReadOnlyList<HistoryEntry> Entries => Array.AsReadOnly(_catalog.History);
    public HistoryEntry? Slot(int digit) => _catalog.Slots[digit];
    public long TotalBytes => _catalog.History.Sum(e => e.Bytes);
    public bool Available => !_unavailable && !_disposed;
    public string? Warning { get; private set; }
    public event Action? Changed;
    public event Action<string>? Problem;

    public HistoryStore(string? directory, int maxCount, long maxBytes)
    {
        ValidateLimits(maxCount, maxBytes);
        _maxCount = maxCount;
        _maxBytes = maxBytes;
        _files = new HistoryFiles(directory ?? string.Empty);
        try
        {
            if (string.IsNullOrEmpty(directory)) throw new IOException();
            var loaded = _files.Load();
            _catalog = loaded with
            {
                History = loaded.History.Select(AttachPreview).ToArray(),
                Slots = loaded.Slots.Select(e => e == null ? null : AttachPreview(e)).ToArray()
            };
        }
        catch (Exception)
        {
            // Fail closed: do not overwrite unreadable data with an empty index.
            _unavailable = true;
            Warning = "剪贴板存储无法打开，已停止写入。请检查目录权限、占用情况、数据版本和当前 Windows 用户。";
            _files.Dispose();
            return;
        }
        try
        {
            var trimmed = Limit(_catalog, maxCount, maxBytes);
            if (trimmed != _catalog)
            {
                _files.Save(trimmed);
                _catalog = trimmed;
            }
        }
        catch (Exception) { Warning = WriteFailure; }
        try { _files.Recover(_catalog); }
        catch (Exception) { Warning = CleanupFailure; }
    }

    private HistoryEntry AttachPreview(HistoryEntry entry) => !entry.IsImage ? entry :
        entry with { Preview = () => Thumbnail(entry.Id) };

    // The UI needs only visible rows. Never decode the original images to
    // populate the list or retain an unbounded collection of thumbnail bytes.
    private byte[]? Thumbnail(Guid id)
    {
        lock (_thumbnails)
        {
            if (_disposed) return null;
            if (_thumbnails.TryGetValue(id, out var cached)) return cached;
            if (_thumbnails.Count >= 48) _thumbnails.RemoveAt(0);
            try { return _thumbnails[id] = _files.Thumbnail(id); }
            catch (Exception)
            {
                _thumbnails[id] = null;
                _damaged.Add(id);
            }
        }
        Problem?.Invoke("缩略图读取失败，请尝试查看原图。");
        return null;
    }

    public ClipContent Read(HistoryEntry entry)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try { return _files.ReadContent(entry); }
        catch (Exception)
        {
            lock (_thumbnails)
            {
                if (_catalog.All().Any(e => e.Id == entry.Id)) _damaged.Add(entry.Id);
            }
            throw new IOException(ReadFailure);
        }
    }

    public void Add(ClipContent content)
    {
        bool skipped = false;
        Update(current =>
        {
            if (content.Bytes > _maxBytes)
            {
                skipped = true;
                return current;
            }
            var entry = FindOrSave(current, content) with { CopiedAt = DateTimeOffset.Now };
            var ordered = current.History.Where(e => e.Id != entry.Id).Prepend(entry).ToArray();
            return Limit(current with { History = ordered }, _maxCount, _maxBytes);
        });
        if (skipped) Problem?.Invoke("单条内容超过历史容量上限，已跳过本次复制。");
    }

    public void Bind(int digit, ClipContent? content)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)digit, 9u);
        Update(current =>
        {
            var slots = (HistoryEntry?[])current.Slots.Clone();
            slots[digit] = content == null ? null : FindOrSave(current, content);
            return current with { Slots = slots };
        });
    }

    public void Remove(Guid id) => Update(current => current with
        { History = current.History.Where(e => e.Id != id).ToArray() });

    public void Clear() => Update(current => current with { History = [] });

    public void SetLimits(int maxCount, long maxBytes)
    {
        ValidateLimits(maxCount, maxBytes);
        Update(current => Limit(current, maxCount, maxBytes), () =>
        {
            _maxCount = maxCount;
            _maxBytes = maxBytes;
        });
    }

    private static void ValidateLimits(int count, long bytes)
    {
        if (count is < 1 or > 5000) throw new ArgumentOutOfRangeException(nameof(count));
        if (bytes is < 1 or > 8192L * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(bytes));
    }

    private static Catalog Limit(Catalog data, int maxCount, long maxBytes)
    {
        long remaining = maxBytes;
        int keep = 0;
        foreach (var entry in data.History)
        {
            if (keep >= maxCount || remaining < entry.Bytes) break;
            remaining -= entry.Bytes;
            keep++;
        }
        return keep == data.History.Length ? data : data with { History = data.History[..keep] };
    }

    private HistoryEntry FindOrSave(Catalog data, ClipContent content)
    {
        var payload = content.Png ?? ClipContent.Utf8.GetBytes(content.Text!);
        try
        {
            string digest = Convert.ToHexString(SHA256.HashData(payload));
            var existing = data.All().FirstOrDefault(e => e.IsImage == (content.Png != null) && e.Digest == digest);
            if (existing != null && _files.Exists(existing))
            {
                lock (_thumbnails)
                    if (!_damaged.Contains(existing.Id)) return existing;
            }
            // Repair a missing or unreadable blob on a fresh copy of the same
            // content, preserving all references including independent slots.
            var entry = existing ?? new HistoryEntry(Guid.NewGuid(), DateTimeOffset.Now, content.Bytes,
                content.Width, content.Height, content.Summary(), digest);
            _files.Store(entry.Id, payload, entry.IsImage ? content.CreateThumbnail() : null);
            Forget(entry.Id);
            return AttachPreview(entry);
        }
        finally { if (content.Png == null) CryptographicOperations.ZeroMemory(payload); }
    }

    private void Forget(Guid id)
    {
        lock (_thumbnails)
        {
            _thumbnails.Remove(id);
            _damaged.Remove(id);
        }
    }

    // Readers receive a complete snapshot. Mutations publish only after the
    // encrypted index has reached disk, including the ten independent slots.
    private void Update(Func<Catalog, Catalog> change, Action? committed = null)
    {
        bool cleanupFailed = false;
        lock (_writer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_unavailable) throw new IOException(Warning);
            var previous = _catalog;
            Catalog next;
            try
            {
                next = change(previous);
                if (next != previous) _files.Save(next);
            }
            catch (Exception)
            {
                // A failed write may leave newly staged encrypted blobs. The
                // previous catalog is still authoritative.
                try { _files.Recover(previous); }
                catch (Exception) { Warning = CleanupFailure; }
                throw new IOException(WriteFailure);
            }
            committed?.Invoke();
            if (next == previous) return;
            _catalog = next;
            var live = next.All().Select(e => e.Id).ToHashSet();
            foreach (var old in previous.All().Select(e => e.Id).Distinct().Where(id => !live.Contains(id)))
            {
                Forget(old);
                try { _files.Delete(old); }
                catch (Exception) { cleanupFailed = true; }
            }
        }
        Changed?.Invoke();
        if (cleanupFailed) Problem?.Invoke(CleanupFailure);
    }

    public void Dispose()
    {
        lock (_writer)
        {
            if (_disposed) return;
            _disposed = true;
            _files.Dispose();
            _catalog = Catalog.Empty;
            lock (_thumbnails)
            {
                _thumbnails.Clear();
                _damaged.Clear();
            }
            Changed = null;
            Problem = null;
        }
    }
}
