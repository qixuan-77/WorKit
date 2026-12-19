using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;

namespace WorKit;

// All fixtures are synthetic. Never open an installed vault or the Windows clipboard.
internal static class HistoryTests
{
    private const long Capacity = 256L * 1024 * 1024;

    public static void Run()
    {
        string root = Path.Combine(AppContext.BaseDirectory, $"history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        RoundTrip(Path.Combine(root, "roundtrip"));
        Limits(Path.Combine(root, "limits"));
        Corruption(Path.Combine(root, "damage"));
        Failure(Path.Combine(root, "transactions"));
        ParallelAccess(Path.Combine(root, "parallel"));
    }

    private static HistoryStore Open(string directory)
    {
        var store = new HistoryStore(directory, 200, Capacity);
        Check(store.Available && store.Warning == null, "Unexpected storage warning on fresh or reopened vault");
        return store;
    }

    private static void RoundTrip(string directory)
    {
        string secret = $"DEMO-{Guid.NewGuid():N}";
        string original = $"  \t{secret}\r\n\t中文\n𠮷 && 42 \r  ";
        var text = ClipContent.FromText(original);
        byte[] png;
        using (var source = new Bitmap(3840, 2160))
        using (var stream = new MemoryStream())
        {
            using (var graphics = Graphics.FromImage(source)) graphics.Clear(Color.SteelBlue);
            source.SetPixel(3800, 2100, Color.FromArgb(95, 24, 47, 77));
            source.Save(stream, ImageFormat.Png);
            png = stream.ToArray();
        }
        byte[] invalid = (byte[])png.Clone();
        BinaryPrimitives.WriteInt32BigEndian(invalid.AsSpan(16), int.MaxValue);
        Reject<InvalidDataException>(() => ClipContent.FromPng(invalid));
        BinaryPrimitives.WriteInt32BigEndian(invalid.AsSpan(16), 24_000);
        Reject<InvalidDataException>(() => ClipContent.FromPng(invalid));
        Reject<InvalidDataException>(() => ClipContent.FromText("a\0b"));
        var image = ClipContent.FromPng(png);
        Guid first;
        using (var store = Open(directory))
        {
            Check(!store.Entries.Any() && Enumerable.Range(0, 10).All(d => store.Slot(d) == null), "Expected empty vault");
            int changed = 0;
            store.Changed += () => changed++;
            store.Add(text);
            first = store.Entries.Single().Id;
            store.Bind(1, text);
            store.Add(image);
            store.Bind(2, store.Read(store.Entries[0]));
            store.Add(image);
            store.Add(text);
            Check(changed == 6 && store.Entries.Count == 2 && store.Entries[0].Id == first &&
                store.Slot(1)?.Id == first && store.Entries[1].Id == store.Slot(2)?.Id, "Deduplication or binding");
            Check(store.TotalBytes == Encoding.UTF8.GetByteCount(original) + png.Length, "Size excludes fixed items");
            VerifyEncrypted(directory, secret);
        }
        using (var store = Open(directory))
        {
            Check(store.Entries.Count == 2 && store.Entries[0].Id == first, "Order after restart");
            Check(store.Read(store.Entries[0]).Text == original, "Unicode, whitespace and line break preservation");
            var entry = store.Entries[1];
            Check(entry.IsImage && entry.Width == 3840 && entry.Height == 2160, "Resolution after restart");
            using var thumbStream = new MemoryStream(entry.Thumbnail!);
            using var thumb = new Bitmap(thumbStream);
            Check(thumb.Size == new Size(96, 54), "Thumbnail aspect ratio or resolution");
            store.Remove(first);
            Check(store.Entries.Count == 1 && store.Read(store.Slot(1)!).Text == original, "Deleting source changed slot");
            store.Clear();
            Check(store.Entries.Count == 0 && store.TotalBytes == 0, "History clear");
            VerifyEncrypted(directory, secret);
        }
        using (var store = Open(directory))
        {
            var restored = store.Read(store.Slot(2)!);
            Check(restored.Png!.SequenceEqual(png) && store.Read(store.Slot(1)!).Text == original,
                "Fixed contents after clear and restart");
            using var decoded = restored.DecodeImage();
            Check(decoded.GetPixel(3800, 2100).ToArgb() == Color.FromArgb(95, 24, 47, 77).ToArgb(),
                "Full-size alpha channel");
            store.Add(text);
            Check(store.Entries[0].Id == store.Slot(1)!.Id, "Binding badge after recopy");
            store.Clear();
            store.Bind(1, null);
            store.Bind(2, null);
            Check(!Directory.EnumerateFiles(directory, "*.clip").Any() &&
                !Directory.EnumerateFiles(directory, "*.thumb").Any(), "Unreferenced encrypted files");
            Check(ClipContent.FromText(new string('A', 143) + "𠮷").Summary().Length == 143, "Split surrogate");
        }
    }

    private static void VerifyEncrypted(string directory, string marker)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (Path.GetFileName(file) == "vault.lock") continue;
            Check(Path.GetExtension(file) is ".dpapi" or ".clip" or ".thumb", "Unexpected temporary file");
            var bytes = File.ReadAllBytes(file);
            Check(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)) < 0 &&
                bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(marker)) < 0 &&
                bytes.AsSpan().IndexOf("PNG\r\n\u001a\n"u8) < 0, "Plaintext in vault or preview");
            byte[] entropy = Encoding.UTF8.GetBytes("WorKit/Clipboard/v1/" + Path.GetFileName(file));
            byte[] clear = ProtectedData.Unprotect(bytes, entropy, DataProtectionScope.CurrentUser);
            Check(clear.Length > 0, "Missing DPAPI plaintext");
            CryptographicOperations.ZeroMemory(clear);
            Reject<CryptographicException>(() => ProtectedData.Unprotect(bytes, [1, 2], DataProtectionScope.CurrentUser));
        }
    }

    private static void Limits(string directory)
    {
        using var store = Open(directory);
        for (int i = 0; i < 202; i++) store.Add(ClipContent.FromText($"DEMO-{i}"));
        Check(store.Entries.Count == 200 && store.Entries[^1].Summary == "DEMO-2" &&
            store.Entries[0].Summary == "DEMO-201", "Count eviction");
        store.Bind(0, store.Read(store.Entries[^1]));
        store.SetLimits(3, Capacity);
        Check(store.Entries.Count == 3 && store.Entries[^1].Summary == "DEMO-199", "Count change");
        store.SetLimits(3, 16);
        Check(store.Entries.Count == 2 && store.TotalBytes == 16, "Byte limit change");
        int skipped = 0;
        store.Problem += _ => skipped++;
        store.Add(ClipContent.FromText(new string('a', 17)));
        Check(skipped == 1 && store.Entries.Count == 2 && store.TotalBytes == 16, "Oversized single item");
        store.Add(ClipContent.FromText("   "));
        Check(store.TotalBytes == 11 && store.Read(store.Entries[0]).Text == "   ", "Whitespace-only text");
        store.Clear();
        store.SetLimits(200, Capacity);
        // Nine distinct 32 MiB payloads cross the actual default 256 MiB limit.
        for (int i = 0; i < 9; i++)
            store.Add(ClipContent.FromText(new string((char)('A' + i), 32 * 1024 * 1024)));
        Check(store.TotalBytes == Capacity && store.Entries.Count == 8 &&
            store.Entries[^1].Summary[0] == 'B' && store.Read(store.Slot(0)!).Text == "DEMO-2", "256 MiB eviction");
        store.Clear();
        store.Bind(0, null);
    }

    private static void Corruption(string directory)
    {
        using (var original = Open(directory))
        {
            original.Add(ClipContent.FromText("DEMO index"));
            original.Add(ClipContent.FromText("DEMO item"));
            original.Bind(3, original.Read(original.Entries[0]));
        }
        string orphan = Path.Combine(directory, $"{Guid.NewGuid():N}.pending");
        File.WriteAllBytes(orphan, [1, 2]);
        using (var reopened = Open(directory))
        {
            Check(!File.Exists(orphan), "Abandoned staging file");
            File.WriteAllBytes(Path.Combine(directory, $"{reopened.Entries[0].Id:N}.clip"), [0, 1, 2, 3]);
            Reject<IOException>(() => reopened.Read(reopened.Entries[0]));
            Check(reopened.Read(reopened.Entries[1]).Text == "DEMO index", "Damaged payload affected other entries");
            reopened.Add(ClipContent.FromText("DEMO item"));
            Check(reopened.Read(reopened.Slot(3)!).Text == "DEMO item", "Failed to repair known damaged payload");
        }
        string index = Path.Combine(directory, "index.dpapi");
        byte[] invalid = ProtectedData.Protect([4, 5], [6], DataProtectionScope.CurrentUser);
        File.WriteAllBytes(index, invalid);
        using var damaged = new HistoryStore(directory, 200, Capacity);
        Check(!damaged.Available && damaged.Warning != null && !damaged.Entries.Any(), "Corrupt vault warning");
        Reject<IOException>(() => damaged.Add(ClipContent.FromText("DEMO retry")));
        Check(File.ReadAllBytes(index).SequenceEqual(invalid), "Unreadable index overwritten");
    }

    private static void Failure(string directory)
    {
        using (var store = Open(directory))
        {
            store.Bind(7, ClipContent.FromText("DEMO previous"));
            using var held = File.OpenRead(Path.Combine(directory, "index.dpapi"));
            Reject<IOException>(() => store.Bind(7, ClipContent.FromText("DEMO replacement")));
            Reject<IOException>(() => store.Add(ClipContent.FromText("DEMO lost")));
            Check(store.Read(store.Slot(7)!).Text == "DEMO previous" && !store.Entries.Any(), "Write rollback");
            Check(Directory.EnumerateFiles(directory, "*.clip").Count() == 1, "Rollback cleanup");
            using var other = new HistoryStore(directory, 200, Capacity);
            Check(!other.Available && other.Warning != null, "Concurrent writer was not blocked");
        }
        using var restored = Open(directory);
        Check(restored.Read(restored.Slot(7)!).Text == "DEMO previous", "Previous binding lost after failed write");
        using var blocked = new HistoryStore(Path.Combine(directory, "index.dpapi"), 200, Capacity);
        Check(!blocked.Available && blocked.Warning != null, "Unwritable path");
    }

    private static void ParallelAccess(string directory)
    {
        using (var store = Open(directory))
        {
            Parallel.For(0, 10, digit =>
            {
                var value = ClipContent.FromText($"DEMO-0\r\n\t{digit}");
                store.Add(value);
                store.Bind(digit, value);
                Check(store.Read(store.Slot(digit)!).Text == value.Text, "Concurrent slot write");
            });
            Check(store.Entries.Count == 10, "Concurrent record loss");
            store.Clear();
        }
        using var restored = Open(directory);
        for (int digit = 0; digit < 10; digit++)
        {
            Check(restored.Read(restored.Slot(digit)!).Text == $"DEMO-0\r\n\t{digit}", "Restored slot mismatch");
            restored.Bind(digit, ClipContent.FromText($"DEMO-{digit}"));
            Check(restored.Read(restored.Slot(digit)!).Text == $"DEMO-{digit}", "Slot update");
            restored.Bind(digit, null);
            Check(restored.Slot(digit) == null, "Slot removal");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }
}
