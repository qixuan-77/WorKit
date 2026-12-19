using System.Drawing.Imaging;

namespace WorKit;

// In-memory fixtures only. No live clipboard, foreground, key or token calls.
internal static class ClipboardIoTests
{
    public static void Run()
    {
        var session = new ClipboardSession(42);
        Check(!session.Advance(42) && !session.Advance(0) && session.Advance(43) &&
            !session.Advance(43), "Startup or repeated notification captured.");
        session = new ClipboardSession(48);
        Check(!session.Advance(48) && session.Advance(49), "Resume baseline incorrect.");

        var formats = new ClipboardFormats(0xC001, 0xC002, 0xC003, 0xC004, 0xC005);
        const string sample = "  DEMO 中文 123\r\n\tcode\n 🙂\r  ";
        byte[] text = ClipboardNative.EncodeText(sample);
        var offered = new Dictionary<uint, byte[]> { [ClipboardFormats.Unicode] = [.. text, 65, 0, 0, 0] };
        var read = new List<uint>();
        ClipboardSnapshot? Read()
        {
            read.Clear();
            return formats.Read(offered.ContainsKey, (id, max) =>
            {
                read.Add(id);
                return offered[id].Length <= max ? offered[id] : throw new InvalidDataException();
            });
        }
        Check(Read()?.Decode()?.Text == sample, "Whitespace or Unicode damaged.");
        foreach (var id in new[] { formats.Exclude, formats.ViewerIgnore, ClipboardFormats.FileDrop })
        {
            offered[id] = [1];
            Check(Read() == null && read.Count == 0, "Excluded payload accessed.");
            offered.Remove(id);
        }
        foreach (byte[] flag in new byte[][] { [], [1], [0, 0, 0, 0], [2, 0, 0, 0] })
        {
            offered[formats.AllowHistory] = flag;
            Check(Read() == null && read.SequenceEqual([formats.AllowHistory]), "Privacy flag ignored.");
        }
        offered[formats.AllowHistory] = [1, 0, 0, 0];
        Check(Read()?.Decode()?.Text == sample, "Allowed payload excluded.");
        offered.Clear();

        using var source = new Bitmap(5, 3);
        source.SetPixel(0, 0, Color.Magenta);
        source.SetPixel(2, 1, Color.FromArgb(128, 65, 39, 42));
        source.SetPixel(4, 2, Color.Blue);
        using var png = new MemoryStream();
        source.Save(png, ImageFormat.Png);
        var content = ClipContent.FromPng(png.ToArray());
        byte[] dib = ClipboardNative.EncodeDib(content);
        offered[formats.Png] = [.. png.ToArray(), 1, 1, 1];
        offered[ClipboardFormats.Dib] = dib;
        var capture = Read()!.Decode()!;
        Check(capture.Png!.SequenceEqual(png.ToArray()) && read.SequenceEqual([formats.Png]),
            "Multiple formats caused duplicate data or PNG changed.");
        using (var decoded = capture.DecodeImage())
            Check(decoded.GetPixel(2, 1).A == 128, "PNG alpha lost.");
        offered.Remove(formats.Png);
        using (var decoded = Read()!.Decode()!.DecodeImage())
            Check(decoded.Size == source.Size && decoded.GetPixel(0, 0).ToArgb() == Color.Magenta.ToArgb() &&
                  decoded.GetPixel(4, 2).ToArgb() == Color.Blue.ToArgb(), "DIB pitch or row order incorrect.");

        // Top-down, masked 32-bit DIBV5 with alpha.
        byte[] v5 = new byte[128];
        void Set(int offset, int value) => BitConverter.GetBytes(value).CopyTo(v5, offset);
        Set(0, 124); Set(4, 1); Set(8, -1); Set(12, (32 << 16) | 1); Set(16, 3);
        Set(40, 0xff0000); Set(44, 0xff00); Set(48, 0xff); Set(52, -16777216);
        Set(124, 0x7f102030);
        using (var decoded = new ClipboardSnapshot(ClipboardFormats.DibV5, v5).Decode()!.DecodeImage())
            Check(decoded.GetPixel(0, 0).ToArgb() == 0x7f102030, "DIBV5 alpha lost.");
        byte[] repeated = [.. v5[..124], .. v5[40..52], .. v5[124..]];
        using (var decoded = new ClipboardSnapshot(ClipboardFormats.DibV5, repeated).Decode()!.DecodeImage())
            Check(decoded.GetPixel(0, 0).ToArgb() == 0x7f102030, "Extra RGB masks interpreted as pixels.");
        Set(8, int.MinValue);
        Reject(ClipboardFormats.DibV5, v5);
        Reject(ClipboardFormats.Dib, dib[..^1]);
        Reject(ClipboardFormats.Unicode, text[..^2]);
        Reject(formats.Png, png.ToArray()[..^3]);
        Reject(formats.Png, [0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 0, 0]);
        CheckPaste();
    }

    private static void Reject(uint format, byte[] input)
    {
        try { _ = new ClipboardSnapshot(format, input).Decode(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid clipboard data accepted.");
    }

    private static void CheckPaste()
    {
        var target = new PasteTarget(1, 2, 3, 4, 4, new Rectangle(3, 5, 1, 13));
        Check(PasteTarget.CanSend(8192, 8192) && !PasteTarget.CanSend(8192, 12288) &&
            !PasteTarget.CanSend(null, 8192) && !PasteTarget.CanSend(8192, null), "Integrity check incorrect.");
        uint Forbidden(PasteService.Input[] batch) => throw new InvalidOperationException("Unsafe input request.");
        PasteTarget?[] changed = [null, target with { Window = 2 }, target with { ProcessId = 9 },
            target with { ThreadId = 6 }, target with { Focus = 9 }, target with { Caret = 0 },
            target with { Position = Rectangle.Empty }];
        foreach (var other in changed)
            Check(!PasteService.TrySend(target, other, true, false, Forbidden), "Target change ignored.");
        Check(!PasteService.TrySend(null, null, true, false, Forbidden) &&
              !PasteService.TrySend(target, target, true, true, Forbidden) &&
              !PasteService.TrySend(target, target, false, false, Forbidden), "Unsafe paste permitted.");
        for (uint sent = 0; sent <= 4; sent++)
        {
            int calls = 0;
            var accepted = PasteService.TrySend(target, target, true, false, batch =>
            {
                if (++calls == 1)
                {
                    Check(batch.All(i => i.Type == 1) && batch.Select(i => (Keys)i.Key)
                        .SequenceEqual([Keys.ControlKey, Keys.V, Keys.V, Keys.ControlKey]) &&
                        batch.Select(i => i.Flags).SequenceEqual([0u, 0u, 2u, 2u]), "Unexpected input request.");
                    return sent;
                }
                Check(batch.All(i => i.Flags == 2) && batch.Length == (sent == 2 ? 2 : 1),
                    "Partial injection retried key-down.");
                return (uint)batch.Length;
            });
            Check(accepted == (sent == 4) && calls == (sent is 0 or 4 ? 1 : 2), "Input count handling incorrect.");
        }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
