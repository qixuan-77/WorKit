using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace WorKit;

internal static class OcrTests
{
    public static void Run()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "fixtures",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff"));
        Directory.CreateDirectory(folder);
        Console.WriteLine($"OCR fixtures: {folder}");

        const string first = "软件测试，Windows 2026";
        const string middle = "编号 583729";
        const string last = "Hello World! 中文识别。";
        using var source = new Bitmap(442, 184, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(source))
        using (var font = new Font("Microsoft YaHei UI", 26, GraphicsUnit.Pixel))
        using (var format = StringFormat.GenericTypographic)
        {
            graphics.Clear(Color.White);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString(first, font, Brushes.Black, 24, 15, format);
            graphics.DrawString(middle, font, Brushes.Black, 24, 71, format);
            graphics.DrawString(last, font, Brushes.Black, 24, 127, format);
        }

        using var model = new CanvasModel(source);
        var selection = new Rectangle(6, 5, 430, 174);
        using var original = model.Export(selection);
        string before = ReadFixture(folder, "mixed", original, first, middle, last);

        // Cover just the middle row. The unmasked lines must still be readable.
        model.Commit(new Mark(Tool.Mosaic, [new(12, 64), new(268, 112)],
            Color.Black, 1, 26, 24));
        using var redacted = model.Export(selection);
        string after = ReadFixture(folder, "mosaic", redacted, first, last);

        using var blank = new Bitmap(230, 68, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(blank)) graphics.Clear(Color.White);
        string empty = ReadFixture(folder, "blank", blank);

        // Compare words and numbers including the original spaces. Separate
        // this from the punctuation checks because the model sometimes emits
        // a full-width equivalent of an ASCII punctuation mark.
        CheckLines(before, first, middle, last);
        CheckLines(after, first, last);
        if (empty.Length != 0)
            throw new InvalidOperationException("Unexpected text on a white bitmap.");
        CheckDarkText(folder);
        CheckGradient(folder);
    }

    private static void CheckDarkText(string folder)
    {
        const string report = "Project report 2048";
        const string chinese = "中文连续文字";
        const string office = "工具 Office 365 示例";
        const string compact = "File2026";
        using var dark = new Bitmap(326, 188, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(dark))
        using (var font = new Font("Microsoft YaHei UI", 19, GraphicsUnit.Pixel))
        {
            g.Clear(Color.FromArgb(37, 42, 50));
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(report, font, Brushes.White, 18, 12);
            g.DrawString(chinese, font, Brushes.White, 18, 56);
            g.DrawString(office, font, Brushes.White, 18, 100);
            g.DrawString(compact, font, Brushes.White, 18, 144);
        }
        string darkText = ReadFixture(folder, "dark", dark, report, chinese, office, compact);
        CheckLines(darkText, report, chinese, office, compact);
    }

    private static void CheckGradient(string folder)
    {
        using var bitmap = new Bitmap(380, 76, PixelFormat.Format32bppRgb);
        const string text = "ScreenTest2026中文识别";
        using (var g = Graphics.FromImage(bitmap))
        using (var font = new Font("Microsoft YaHei UI", 23, GraphicsUnit.Pixel))
        using (var brush = new LinearGradientBrush(new Rectangle(Point.Empty, bitmap.Size),
            Color.LightBlue, Color.LemonChiffon, LinearGradientMode.Horizontal))
        {
            g.FillRectangle(brush, new Rectangle(Point.Empty, bitmap.Size));
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, font, Brushes.Black, 14, 19);
        }
        CheckLines(ReadFixture(folder, "gradient", bitmap, text), text);
    }

    private static void CheckLines(string actual, params string[] expected)
    {
        static string Content(string text) => new(text.Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray());
        if (!actual.ReplaceLineEndings("\n").Split('\n').Select(Content).SequenceEqual(expected.Select(Content)))
            throw new InvalidOperationException("OCR content, spaces or reading order changed.");
    }

    private static string ReadFixture(string folder, string name, Bitmap bitmap, params string[] lines)
    {
        bitmap.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
        var timer = Stopwatch.StartNew();
        string actual = OcrEngine.Read(bitmap);
        timer.Stop();
        string expected = string.Join(Environment.NewLine, lines);
        Console.WriteLine($"OCR {name} ({bitmap.Width}x{bitmap.Height}, {timer.ElapsedMilliseconds} ms)");
        Console.WriteLine($"  原文「{expected.ReplaceLineEndings(@"\n")}」");
        Console.WriteLine($"  识别「{actual.ReplaceLineEndings(@"\n")}」");
        Console.WriteLine(expected == actual ? "  逐字一致" : "  存在差异，以上保留原始标点、空格和换行");
        return actual;
    }
}
