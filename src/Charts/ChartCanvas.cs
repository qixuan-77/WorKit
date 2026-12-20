using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace WorKit;

/// <summary>Fixed pixel typography on an opaque output, independent of the editor monitor DPI.</summary>
internal sealed partial class ChartCanvas : IDisposable
{
    private readonly Bitmap _probe = new(1, 1);
    private readonly Font _title = new("Microsoft YaHei UI", 34, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _label = new("Microsoft YaHei UI", 22, GraphicsUnit.Pixel);
    private readonly Font _bold = new("Microsoft YaHei UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _small = new("Microsoft YaHei UI", 19, GraphicsUnit.Pixel);
    private readonly Chart _chart;
    private readonly Color[] _colors;
    private readonly Graphics _measure;
    private const int Margin = 50;

    public ChartCanvas(Chart chart)
    {
        _chart = chart;
        _measure = Graphics.FromImage(_probe);
        _measure.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        int[] colors = chart.Palette switch
        {
            "paper" => [0x2166ac, 0xd6604d, 0x23886b, 0x7250a4, 0xd59a36, 0x40556e, 0x9a4377, 0x5d94ab],
            "blue" => [0x215cba, 0x429ada, 0x183a68, 0x59c4de, 0x5b5fbd, 0x326c83, 0x8598da, 0x244989],
            "green" => [0x268257, 0x90b344, 0x184c48, 0x57b598, 0x65912d, 0x297589, 0x729777, 0x35683d],
            "warm" => [0xd95338, 0xf5a735, 0xb82d58, 0xe79176, 0x943128, 0xb77038, 0x9e6554, 0xefa79e],
            "purple" => [0x7443bb, 0xc55899, 0x3e458d, 0xaa83e2, 0x7851e0, 0x933976, 0x715589, 0x746eaf],
            _ => [0x007c73, 0xe2873d, 0x377ac2, 0x805fc4, 0x4aa9ac, 0xc04670, 0x52667f, 0xa29e37]
        };
        _colors = colors.Select(c => Color.FromArgb(c | unchecked((int)0xff000000))).ToArray();
    }

    private int Width(string text, Font font) => (int)Math.Ceiling(_measure.MeasureString(text, font).Width);

    private static void Text(Graphics g, string text, Font font, Color color, float x, float y,
        StringAlignment align = StringAlignment.Near)
    {
        using var ink = new SolidBrush(color);
        using var format = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, ink, new PointF(x, y), format);
    }

    private int MinimumWidth => Math.Max(1000, Width(_chart.Title, _title) + 2 * Margin + 200);

    private Bitmap Draw(int width, int height, Action<Graphics> paint)
    {
        if (width > 10000 || height > 10000 || (long)width * height > 20_000_000)
            throw new InvalidDataException("图表过大，请减少数据、缩短文字或分段截图。");
        var image = new Bitmap(width, height);
        try
        {
            using var g = Graphics.FromImage(image);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.White);
            Theme.Round(g, new Rectangle(Margin, 38, 7, 35), 3, _colors[0]);
            string heading = _chart.Title.Length > 0 ? _chart.Title : _chart is Diagram ? "关系图" : "统计图";
            Text(g, heading, _title, Theme.Ink, Margin + 22, 54);
            if (_chart is Plot { Estimated: true })
            {
                Theme.Round(g, new Rectangle(width - Margin - 128, 33, 128, 46), 8, Theme.Rose);
                Text(g, "估算值", _bold, Theme.Warning, width - Margin - 64, 55, StringAlignment.Center);
            }
            paint(g);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    public void Dispose()
    {
        _title.Dispose();
        _label.Dispose();
        _bold.Dispose();
        _small.Dispose();
        _measure.Dispose();
        _probe.Dispose();
    }
}
