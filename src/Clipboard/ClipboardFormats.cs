using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WorKit;

// Only these native formats are copied into our process. Never deserialize OLE objects.
internal readonly record struct ClipboardFormats(uint Exclude, uint AllowHistory, uint ViewerIgnore, uint Png, uint MimePng)
{
    public const uint Unicode = 13, Dib = 8, DibV5 = 17, FileDrop = 15;

    public static ClipboardFormats Register() => new(
        RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),
        RegisterClipboardFormat("CanIncludeInClipboardHistory"), RegisterClipboardFormat("Clipboard Viewer Ignore"),
        RegisterClipboardFormat("PNG"), RegisterClipboardFormat("image/png"));

    public bool CanRecord => Exclude != 0 && AllowHistory != 0 && ViewerIgnore != 0;

    // Check exclusions before requesting even a single byte of the payload. An
    // unreadable or malformed history flag does not constitute permission.
    public ClipboardSnapshot? Read(Func<uint, bool> available, Func<uint, int, byte[]?> copy)
    {
        if (!CanRecord || available(Exclude) || available(ViewerIgnore) || available(FileDrop)) return null;
        if (available(AllowHistory))
        {
            byte[]? flag = copy(AllowHistory, 64);
            if (flag is not { Length: >= 4 } || BinaryPrimitives.ReadUInt32LittleEndian(flag) != 1)
                return null;
        }

        // A single copy can expose several representations. Prefer lossless PNG,
        // then editable text (Office also advertises bitmaps for text selections).
        foreach (uint format in new[] { Png, MimePng, Unicode, DibV5, Dib })
        {
            if (format == 0 || !available(format)) continue;
            int limit = format switch
            {
                Unicode => ClipContent.MaxBytes * 2 + 2,
                Dib or DibV5 => ClipContent.MaxPixels * 4 + 4096,
                _ => ClipContent.MaxBytes
            };
            if (copy(format, limit) is { Length: > 0 } data)
                return new ClipboardSnapshot(format, data);
        }
        return null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string format);
}

internal sealed record ClipboardSnapshot(uint Format, byte[] Data)
{
    public ClipContent? Decode()
    {
        if (Format == ClipboardFormats.Unicode)
        {
            // GlobalSize can include unused bytes after the first terminator.
            var characters = MemoryMarshal.Cast<byte, char>(Data.AsSpan());
            int end = characters.IndexOf('\0');
            if (end < 0) throw new InvalidDataException();
            return end == 0 ? null : ClipContent.FromText(new string(characters[..end]));
        }
        if (Format is ClipboardFormats.Dib or ClipboardFormats.DibV5)
        {
            using Bitmap image = ReadDib(Data);
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Png);
            return ClipContent.FromPng(stream.ToArray());
        }

        // Trim allocation slack after IEND. FromPng validates signature and dimensions.
        for (int pos = 8; pos <= Data.Length - 12;)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(pos));
            if (length > Data.Length - pos - 12) break;
            bool last = length == 0 && Data.AsSpan(pos + 4, 4).SequenceEqual("IEND"u8);
            pos += (int)length + 12;
            if (last) return ClipContent.FromPng(pos == Data.Length ? Data : Data[..pos]);
        }
        throw new InvalidDataException();
    }

    // Accept packed, uncompressed RGB and common 32-bit BGRA bitfields. Convert
    // raw rows directly instead of handing arbitrary profile paths to a codec.
    private static Bitmap ReadDib(byte[] data)
    {
        int Number(int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        if (data.Length < 40) throw new InvalidDataException();
        int header = Number(0), width = Number(4), signedHeight = Number(8);
        int bits = BitConverter.ToUInt16(data, 14), compression = Number(16), colors = Number(32);
        if (header is not (40 or 52 or 56 or 108 or 124) || header > data.Length ||
            width < 1 || width > ClipContent.MaxSide || signedHeight == 0 ||
            Math.Abs((long)signedHeight) > ClipContent.MaxSide ||
            Math.Abs((long)signedHeight * width) > ClipContent.MaxPixels ||
            BitConverter.ToUInt16(data, 12) != 1 || bits is not (1 or 4 or 8 or 16 or 24 or 32) ||
            compression is not (0 or 3) || colors is < 0 or > 256)
            throw new InvalidDataException();

        int height = Math.Abs(signedHeight);
        int row = ((width * bits + 31) / 32) * 4;
        int palette = bits <= 8 && colors == 0 ? 1 << bits : colors;
        int start = header + palette * 4 + (compression == 3 && header == 40 ? 12 : 0);
        if (start + (long)row * height > data.Length) throw new InvalidDataException();
        // Some CF_BITMAP -> CF_DIBV5 conversions repeat the three color
        // masks after the extended header. Skip only a complete extra set
        // matching the header, never the first three pixels of a packed DIB.
        if (header >= 52 && bits is 16 or 32 && palette == 0 &&
            start + 12L + (long)row * height <= data.Length &&
            Number(40) != 0 && data.AsSpan(40, 12).SequenceEqual(data.AsSpan(start, 12)))
            start += 12;
        bool rgb565 = false;
        if (compression == 3)
        {
            var masks = (bits, Number(40), Number(44), Number(48));
            rgb565 = masks == (16, 0xf800, 0x07e0, 0x001f);
            if (!rgb565 && masks != (16, 0x7c00, 0x03e0, 0x001f) &&
                masks != (32, 0xff0000, 0xff00, 0xff)) throw new InvalidDataException();
        }
        bool alpha = bits == 32 && header >= 56 && Number(52) == unchecked((int)0xff000000);
        var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, image.PixelFormat);
            try
            {
                byte[] line = new byte[width * 4];
                for (int y = 0; y < height; y++)
                {
                    int source = start + row * (signedHeight > 0 ? height - 1 - y : y);
                    for (int x = 0; x < width; x++)
                    {
                        int input = source + x * bits / 8;
                        int dest = x * 4;
                        if (bits <= 8)
                        {
                            int index = data[input] >> (8 - bits - (x * bits % 8)) & ((1 << bits) - 1);
                            if (index >= palette) throw new InvalidDataException();
                            input = header + index * 4;
                        }
                        if (bits == 16)
                        {
                            int color = BitConverter.ToUInt16(data, input);
                            int green = rgb565 ? 63 : 31;
                            line[dest] = (byte)((color & 31) * 255 / 31);
                            line[dest + 1] = (byte)(((color >> 5) & green) * 255 / green);
                            line[dest + 2] = (byte)(((color >> (rgb565 ? 11 : 10)) & 31) * 255 / 31);
                        }
                        else
                        {
                            line[dest] = data[input];
                            line[dest + 1] = data[input + 1];
                            line[dest + 2] = data[input + 2];
                        }
                        line[dest + 3] = alpha ? data[input + 3] : (byte)255;
                    }
                    Marshal.Copy(line, 0, pixels.Scan0 + pixels.Stride * y, line.Length);
                }
            }
            finally { image.UnlockBits(pixels); }
            return image;
        }
        catch { image.Dispose(); throw; }
    }
}
