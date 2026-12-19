using System.Buffers.Binary;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json.Serialization;

namespace WorKit;

internal sealed class ClipContent
{
    // Check dimensions before invoking GDI+. A small compressed PNG may need
    // hundreds of MiB to decode. Bound both encoded and decoded representations.
    public const int MaxBytes = 128 * 1024 * 1024;
    public const int MaxSide = 32_768;
    public const int MaxPixels = 40_000_000;
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    public string? Text { get; }
    public byte[]? Png { get; }
    public long Bytes { get; }
    public int Width { get; }
    public int Height { get; }

    private ClipContent(string text, int bytes) => (Text, Bytes) = (text, bytes);
    private ClipContent(byte[] png, int width, int height) =>
        (Png, Bytes, Width, Height) = (png, png.Length, width, height);

    public static ClipContent FromText(string text)
    {
        if (text.Length == 0 || text.Contains('\0')) throw new InvalidDataException("文字为空或含有空字符。");
        int length = Utf8.GetByteCount(text);
        if (length > MaxBytes) throw new InvalidDataException("文字超过 128 MiB。");
        return new ClipContent(text, length);
    }

    public static ClipContent FromPng(byte[] png)
    {
        ReadOnlySpan<byte> header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (png.Length is < 45 or > MaxBytes || !png.AsSpan().StartsWith(header))
            throw new InvalidDataException("PNG 格式无效或超过 128 MiB。");
        int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        if (!ValidDimensions(width, height)) throw new InvalidDataException("图片尺寸无效或过大。");
        return new ClipContent(png, width, height);
    }

    internal static bool ValidDimensions(int width, int height) =>
        width is > 0 and <= MaxSide && height is > 0 and <= MaxSide && (long)width * height <= MaxPixels;

    public Bitmap DecodeImage()
    {
        using var stream = new MemoryStream(Png ?? throw new InvalidOperationException(), writable: false);
        using var source = (Bitmap)Image.FromStream(stream, false, true);
        if (source.Width != Width || source.Height != Height) throw new InvalidDataException();
        return source.Clone(new Rectangle(0, 0, Width, Height), PixelFormat.Format32bppArgb);
    }

    internal byte[] CreateThumbnail()
    {
        using var stream = new MemoryStream(Png ?? throw new InvalidOperationException(), writable: false);
        using var source = Image.FromStream(stream, false, true);
        if (source.Width != Width || source.Height != Height) throw new InvalidDataException();
        double scale = Math.Min(1, 96d / Math.Max(Width, Height));
        using var thumbnail = new Bitmap(Math.Max(1, (int)Math.Round(Width * scale)),
            Math.Max(1, (int)Math.Round(Height * scale)));
        using (Graphics g = Graphics.FromImage(thumbnail))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new Rectangle(Point.Empty, thumbnail.Size));
        }
        using var output = new MemoryStream();
        thumbnail.Save(output, ImageFormat.Png);
        return output.ToArray();
    }

    internal string Summary()
    {
        if (Text == null) return $"{Width} × {Height}";
        if (Text.Length <= 144) return Text;
        return Text[..(char.IsHighSurrogate(Text[143]) ? 143 : 144)];
    }
}

internal sealed record HistoryEntry(Guid Id, DateTimeOffset CopiedAt, long Bytes,
    int Width, int Height, string Summary, string Digest)
{
    [JsonIgnore] public bool IsImage => Width != 0;
    // Keep thumbnail bytes out of the frequently rewritten encrypted index.
    [JsonIgnore] internal Func<byte[]?>? Preview { get; init; }
    [JsonIgnore] public byte[]? Thumbnail => Preview?.Invoke();
}
