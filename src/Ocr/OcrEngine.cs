using Microsoft.ML.OnnxRuntime;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WorKit;

/// <summary>Local PP-OCRv4 inference on the caller's flattened, cropped bitmap.</summary>
internal static class OcrEngine
{
    private const int LineHeight = 48;

    public static string Read(Bitmap image) => Read(image, CancellationToken.None);

    public static string Read(Bitmap image, CancellationToken cancellation) => Read(image, cancellation, null);

    internal static string Read(Bitmap image, CancellationToken cancellation, Action<Rectangle, string>? onWord)
    {
        if (image.Width < 3 || image.Height < 3) return "";
        cancellation.ThrowIfCancellationRequested();
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            InterOpNumThreads = 1,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        using var run = new RunOptions();
        string folder = Path.Combine(AppContext.BaseDirectory, "models");

        List<Rectangle> boxes;
        using (var detector = new InferenceSession(Path.Combine(folder, "det.onnx"), options))
            boxes = Detect(image, detector, run, cancellation);
        if (boxes.Count == 0) return "";

        cancellation.ThrowIfCancellationRequested();
        using var recognizer = new InferenceSession(Path.Combine(folder, "rec.onnx"), options);
        string[] alphabet = recognizer.ModelMetadata.CustomMetadataMap["character"].Split('\n');
        var lines = new List<string>();
        foreach (var row in GroupRows(boxes))
        {
            var words = new List<string>();
            foreach (Rectangle box in row)
            {
                cancellation.ThrowIfCancellationRequested();
                string text = Recognize(image, box, recognizer, run, alphabet);
                if (text.Length > 0)
                {
                    words.Add(text);
                    onWord?.Invoke(box, text);
                }
            }
            if (words.Count > 0) lines.Add(string.Join(" ", words));
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static List<Rectangle> Detect(Bitmap image, InferenceSession detector,
        RunOptions run, CancellationToken cancellation)
    {
        // Keep small text legible without allocating a detector feature map for
        // the entire virtual desktop. The overlap supplies context on both sides
        // of each seam. Only one strip owns a given text line's center.
        double scale = Math.Min(1920.0 / image.Width,
            Math.Clamp(736.0 / Math.Min(image.Width, image.Height), 1, 3));
        int width = (int)Math.Round(image.Width * scale);
        int count = Math.Max(1, (int)Math.Ceiling(image.Height * scale / 1056));
        int margin = (int)Math.Ceiling(80 / scale);
        var boxes = new List<Rectangle>();
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int start = i * image.Height / count;
            int end = (i + 1) * image.Height / count;
            int y = Math.Max(0, start - margin);
            var strip = Rectangle.FromLTRB(0, y, image.Width, Math.Min(image.Height, end + margin));
            int height = Math.Max(1, (int)Math.Round(strip.Height * scale));
            const int pad = 16;
            int w = (width + 2 * pad + 31) & ~31;
            int h = (height + 2 * pad + 31) & ~31;
            using var input = Prepare(image, strip, new Rectangle(pad, pad, width, height), w, h);
            using var result = detector.Run(run, detector.InputNames, [input], detector.OutputNames);
            var map = result.First().GetTensorDataAsSpan<float>();
            if (map.Length != w * h) throw new InvalidDataException("文字检测模型输出尺寸不匹配。");
            foreach (var region in TextRegions.Find(map, w, h))
            {
                double center = (region.Top + region.Height * 0.5 - pad) / scale + y;
                if (center < start || center >= end) continue;
                var box = Rectangle.FromLTRB(
                    Math.Max(0, (int)Math.Floor((region.Left - pad) / scale)),
                    Math.Max(0, y + (int)Math.Floor((region.Top - pad) / scale)),
                    Math.Min(image.Width, (int)Math.Ceiling((region.Right - pad) / scale)),
                    Math.Min(image.Height, y + (int)Math.Ceiling((region.Bottom - pad) / scale)));
                if (box.Width >= 3 && box.Height >= 3) boxes.Add(box);
            }
        }
        return boxes;
    }

    private static IEnumerable<IEnumerable<Rectangle>> GroupRows(List<Rectangle> boxes)
    {
        static int Middle(Rectangle r) => r.Top + r.Height / 2;
        var row = new List<Rectangle>();
        foreach (var box in boxes.OrderBy(Middle))
        {
            if (row.Count > 0 && Middle(box) - Middle(row[0]) > Math.Min(row[0].Height, box.Height) * 0.45)
            {
                yield return row.OrderBy(r => r.X);
                row = new();
            }
            row.Add(box);
        }
        if (row.Count > 0) yield return row.OrderBy(r => r.X);
    }

    private static string Recognize(Bitmap image, Rectangle box, InferenceSession recognizer,
        RunOptions run, string[] alphabet)
    {
        int width = Math.Clamp((int)Math.Ceiling(LineHeight * (double)box.Width / box.Height), 1, 4096);
        using var input = Prepare(image, box, new Rectangle(0, 0, width, LineHeight),
            Math.Max(320, width), LineHeight);
        using var result = recognizer.Run(run, recognizer.InputNames, [input], recognizer.OutputNames);
        OrtValue output = result.First();
        int classes = alphabet.Length + 2;
        if (output.GetTensorTypeAndShape().Shape[^1] != classes)
            throw new InvalidDataException("文字识别模型与字符表不匹配。");

        // Greedy CTC decoding: index zero separates repeated characters. The
        // final class is a literal space absent from the embedded dictionary.
        var scores = output.GetTensorDataAsSpan<float>();
        int last = 0;
        double confidence = 0;
        var tokens = new List<(string Text, int Center)>();
        int stride = Math.Max(320, width);
        double stepWidth = stride / (double)(scores.Length / classes);
        for (int offset = 0; offset < scores.Length; offset += classes)
        {
            var step = scores.Slice(offset, classes);
            int best = 0;
            for (int c = 1; c < classes; c++)
                if (step[c] > step[best]) best = c;
            if (best != 0 && best != last)
            {
                int center = (int)((offset / classes + 0.5) * stepWidth);
                tokens.Add((best == classes - 1 ? " " : alphabet[best - 1], center));
                confidence += step[best];
            }
            last = best;
        }
        if (tokens.Count == 0 || confidence / tokens.Count < 0.55) return "";
        return WordSpacing.Join(tokens, input.GetTensorDataAsSpan<float>(), width, stride, LineHeight);
    }

    // Both models expect normalized BGR planes. The detector gets a margin in
    // the background color. Recognition padding stays zero after normalization.
    private static OrtValue Prepare(Bitmap source, Rectangle crop, Rectangle target, int width, int height)
    {
        using var resized = new Bitmap(target.Width, target.Height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(resized))
        using (var attributes = new ImageAttributes())
        {
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(source, new Rectangle(Point.Empty, target.Size), crop.X, crop.Y,
                crop.Width, crop.Height, GraphicsUnit.Pixel, attributes);
        }
        static float Normalize(byte channel) => channel / 127.5f - 1f;
        int plane = width * height;
        var data = new float[3 * plane];
        if (target.Top != 0)
        {
            Color bg = resized.GetPixel(0, 0);
            Array.Fill(data, Normalize(bg.B), 0, plane);
            Array.Fill(data, Normalize(bg.G), plane, plane);
            Array.Fill(data, Normalize(bg.R), plane * 2, plane);
        }
        var line = new byte[target.Width * 4];
        var pixels = resized.LockBits(new Rectangle(Point.Empty, target.Size),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < target.Height; y++)
            {
                Marshal.Copy(pixels.Scan0 + y * pixels.Stride, line, 0, line.Length);
                int index = (target.Y + y) * width + target.X;
                for (int x = 0; x < line.Length; x += 4, index++)
                {
                    data[index] = Normalize(line[x]);
                    data[index + plane] = Normalize(line[x + 1]);
                    data[index + plane * 2] = Normalize(line[x + 2]);
                }
            }
        }
        finally { resized.UnlockBits(pixels); }
        return OrtValue.CreateTensorValueFromMemory(data, [1, 3, height, width]);
    }
}
