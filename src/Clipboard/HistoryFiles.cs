using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorKit;

// Index replacement is the commit point. Payloads are written before it,
// and unreachable payloads are reclaimed only after a successful commit.
internal sealed class HistoryFiles(string directory) : IDisposable
{
    private const string Index = "index.dpapi";
    private const int IndexLimit = 16 * 1024 * 1024;
    private FileStream? _lease;

    internal sealed record Catalog(int Version, HistoryEntry[] History, HistoryEntry?[] Slots)
    {
        internal static Catalog Empty => new(1, [], new HistoryEntry?[10]);
        internal IEnumerable<HistoryEntry> All() => History.Concat(Slots.OfType<HistoryEntry>());
    }

    public Catalog Load()
    {
        Directory.CreateDirectory(directory);
        _lease = new FileStream(Path.Combine(directory, "vault.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        byte[] json;
        try { json = Read(Index, IndexLimit); }
        catch (FileNotFoundException)
        {
            // A missing index alongside existing data is not a new store.
            if (Directory.EnumerateFiles(directory, "*.clip").Any()) throw;
            Save(Catalog.Empty);
            return Catalog.Empty;
        }

        try
        {
            var catalog = JsonSerializer.Deserialize<Catalog>(json) ?? throw new InvalidDataException();
            // Future format readers belong here. Never rewrite a newer index.
            if (catalog.Version != 1 || catalog.Slots.Length != 10 || catalog.History.Length > 5000 ||
                catalog.History.Select(e => e.Id).Distinct().Count() != catalog.History.Length)
                throw new InvalidDataException();
            foreach (var entry in catalog.All())
            {
                if (entry.Id == Guid.Empty || entry.Digest.Length != 64 || entry.Summary.Length > 144 ||
                    entry.Bytes is < 1 or > ClipContent.MaxBytes ||
                    (entry.IsImage ? !ClipContent.ValidDimensions(entry.Width, entry.Height) : entry.Height != 0))
                    throw new InvalidDataException();
            }
            return catalog;
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    public void Save(Catalog catalog)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(catalog);
        try
        {
            if (json.Length > IndexLimit) throw new InvalidDataException();
            Write(Index, json);
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    public void Store(Guid id, byte[] payload, byte[]? thumbnail)
    {
        Write($"{id:N}.clip", payload);
        if (thumbnail != null) Write($"{id:N}.thumb", thumbnail);
    }

    public byte[] Thumbnail(Guid id) => Read($"{id:N}.thumb", 64 * 1024);

    public bool Exists(HistoryEntry entry) =>
        File.Exists(Path.Combine(directory, $"{entry.Id:N}.clip")) &&
        (!entry.IsImage || File.Exists(Path.Combine(directory, $"{entry.Id:N}.thumb")));

    public ClipContent ReadContent(HistoryEntry entry)
    {
        var bytes = Read($"{entry.Id:N}.clip", checked((int)entry.Bytes));
        try
        {
            if (bytes.Length != entry.Bytes || Convert.ToHexString(SHA256.HashData(bytes)) != entry.Digest)
                throw new InvalidDataException();
            return entry.IsImage
                ? ClipContent.FromPng(bytes)
                : ClipContent.FromText(ClipContent.Utf8.GetString(bytes));
        }
        finally { if (!entry.IsImage) CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Delete(Guid id)
    {
        File.Delete(Path.Combine(directory, $"{id:N}.clip"));
        File.Delete(Path.Combine(directory, $"{id:N}.thumb"));
    }

    // Only clean files with our generated names after validating the index.
    public void Recover(Catalog catalog)
    {
        var live = catalog.All().Select(e => e.Id).ToHashSet();
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) continue;
            string extension = Path.GetExtension(file);
            if (extension == ".pending" || (extension is ".clip" or ".thumb" && !live.Contains(id)))
                File.Delete(file);
        }
    }

    // Bind each DPAPI envelope to its role and id. Filenames contain no hashes,
    // user text, app names or image details.
    private static byte[] Entropy(string name) => Encoding.UTF8.GetBytes("WorKit/Clipboard/v1/" + name);

    private byte[] Read(string name, int limit)
    {
        using var file = new FileStream(Path.Combine(directory, name), FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        if (file.Length < 1 || file.Length > limit + 8192) throw new InvalidDataException();
        var encrypted = new byte[checked((int)file.Length)];
        file.ReadExactly(encrypted);
        var data = ProtectedData.Unprotect(encrypted, Entropy(name), DataProtectionScope.CurrentUser);
        if (data.Length > limit) throw new InvalidDataException();
        return data;
    }

    private void Write(string name, byte[] data)
    {
        byte[] encrypted = ProtectedData.Protect(data, Entropy(name), DataProtectionScope.CurrentUser);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.pending");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(encrypted);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, Path.Combine(directory, name), overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public void Dispose() => _lease?.Dispose();
}
