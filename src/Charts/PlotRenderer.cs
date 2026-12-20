using System.Globalization;

namespace WorKit;

internal sealed partial class ChartCanvas
{
    private static string Number(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
    private static string Value(decimal? value, string unit) => value.HasValue ?
        Number(value.Value) + (unit is "%" or "‰" ? unit : "") : "—";

    private static decimal[] Ticks(IEnumerable<decimal> values)
    {
        decimal low = Math.Min(0, values.Min()), high = Math.Max(0, values.Max());
        if (low == high) high = 1;
        decimal step = (high - low) / 6;
        decimal power = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)step)));
        step = new[] { 1, 2, 2.5m, 5, 10 }.First(i => i * power >= step) * power;
        low = Math.Floor(low / step) * step;
        high = Math.Ceiling(high / step) * step;
        return Enumerable.Range(0, 1 + (int)((high - low) / step)).Select(i => low + step * i).ToArray();
    }

    public Bitmap Plot(Plot p)
    {
        if (p.Kind == "pie") return Pie(p);
        bool horizontal = p.Kind == "bar", line = p.Kind == "line";
        var values = p.Series.SelectMany(s => s.Values).ToArray();
        var ticks = Ticks(values.OfType<decimal>());
        int tickWidth = ticks.Max(v => Width(Value(v, p.Unit), _small));
        int valueWidth = values.Max(v => Width(Value(v, p.Unit), _bold)) + 12;
        int categoryWidth = p.Categories.Max(c => Width(c, _bold)) + 20;
        string note = (p.Unit == "" ? "" : "单位 " + p.Unit) + (values.Contains(null) ? "   — 缺失" : "");
        int legend = p.Series.Sum(s => Width(s.Name, _label) + 62) + Width(note, _small);
        int count = p.Categories.Length, series = p.Series.Length;
        int start = Margin + (horizontal ? categoryWidth + valueWidth : tickWidth + 16);
        if (line) start = Math.Max(start, Margin + p.Series.Max(s => Width(s.Name, _small)) + 28);
        int end = Margin + (horizontal ? Math.Max(valueWidth, tickWidth) : 0);
        int plotWidth = horizontal ? Math.Max(780, ticks.Length * (tickWidth + 18)) :
            count * Math.Max(categoryWidth, (line ? 1 : series) * valueWidth + 42);
        int width = Math.Max(Math.Max(MinimumWidth, legend + 2 * Margin), start + end + plotWidth);
        plotWidth = width - start - end;
        int plotHeight = horizontal ? count * (series * 44 + 28) : 420;
        int top = horizontal ? 164 : 190;
        int bottom = top + plotHeight;
        float stride = (horizontal ? plotHeight : plotWidth) / (float)count;
        float Center(int c) => (horizontal ? top : start) + (c + 0.5f) * stride;
        float Position(decimal value)
        {
            float ratio = (float)((value - ticks[0]) / (ticks[^1] - ticks[0]));
            return horizontal ? start + ratio * plotWidth : bottom - ratio * plotHeight;
        }

        return Draw(width, bottom + (line ? 120 + series * 38 : 102), g =>
        {
            float x = Margin;
            for (int s = 0; s < series; s++)
            {
                Theme.Round(g, new Rectangle((int)x, 108, 20, 20), 4, _colors[s]);
                Text(g, p.Series[s].Name, _label, Theme.Ink, x + 29, 117);
                x += Width(p.Series[s].Name, _label) + 62;
            }
            Text(g, note, _small, Theme.Muted, width - Margin, 117, StringAlignment.Far);
            for (int c = 0; c < count; c++)
            {
                bool highlight = p.Categories[c] == p.Highlight;
                float at = Center(c);
                if (highlight)
                {
                    using var tint = new SolidBrush(Color.FromArgb(20, _colors[0]));
                    if (horizontal) g.FillRectangle(tint, Margin, at - stride / 2, width - 2 * Margin, stride);
                    else g.FillRectangle(tint, at - stride / 2, top - 26, stride, plotHeight + 96);
                }
                Text(g, p.Categories[c], highlight ? _bold : _label, highlight ? _colors[0] : Theme.Ink,
                    horizontal ? start - valueWidth - 12 : at, horizontal ? at : bottom + 54,
                    horizontal ? StringAlignment.Far : StringAlignment.Center);
            }
            foreach (decimal tick in ticks)
            {
                using var pen = new Pen(tick == 0 ? Theme.Muted : Theme.Line, tick == 0 ? 2f : 1.4f);
                float pos = Position(tick);
                if (horizontal) g.DrawLine(pen, pos, top, pos, bottom);
                else g.DrawLine(pen, start, pos, width - end, pos);
                Text(g, Value(tick, p.Unit), _small, Theme.Muted, horizontal ? pos : start - 14,
                    horizontal ? bottom + 40 : pos, horizontal ? StringAlignment.Center : StringAlignment.Far);
            }
            for (int s = 0; s < series; s++)
            {
                using var fill = new SolidBrush(_colors[s]);
                using var stroke = new Pen(fill, 4);
                float row = bottom + 104 + s * 38;
                if (line)
                {
                    Theme.Round(g, new Rectangle(Margin, (int)row - 6, 14, 14), 3, _colors[s]);
                    Text(g, p.Series[s].Name, _small, Theme.Muted, Margin + 21, row);
                }
                PointF? previous = null;
                List<PointF> markers = [];
                for (int c = 0; c < count; c++)
                {
                    var value = p.Series[s].Values[c];
                    float at = Center(c), pos = Position(value ?? 0);
                    string label = Value(value, p.Unit);
                    if (line)
                    {
                        Text(g, label, _small, Theme.Ink, at, row, StringAlignment.Center);
                        if (value == null) { previous = null; continue; } // A gap must never become a zero or a bridge.
                        var point = new PointF(at, pos);
                        if (previous is { } last) g.DrawLine(stroke, last, point);
                        markers.Add(point);
                        previous = point;
                        continue;
                    }
                    float slot = horizontal ? 44 : Math.Min(Math.Max(valueWidth, 98), (stride - 32) / series);
                    float thick = horizontal ? 29 : Math.Min(slot - 8, 84);
                    at += slot * (s - (series - 1) / 2f);
                    float begin = Math.Min(pos, Position(0)), size = Math.Abs(pos - Position(0));
                    if (horizontal)
                    {
                        g.FillRectangle(fill, begin, at - thick / 2, size, thick);
                        Text(g, label, _bold, Theme.Ink, pos + (value < 0 ? -8 : 8), at,
                            value < 0 ? StringAlignment.Far : StringAlignment.Near);
                    }
                    else
                    {
                        g.FillRectangle(fill, at - thick / 2, begin, thick, size);
                        Text(g, label, _bold, Theme.Ink, at, pos + (value < 0 ? 18 : -19), StringAlignment.Center);
                    }
                }
                foreach (var point in markers)
                {
                    g.FillEllipse(fill, point.X - 7, point.Y - 7, 14, 14);
                    g.FillEllipse(Brushes.White, point.X - 3, point.Y - 3, 6, 6);
                }
            }
        });
    }

    private Bitmap Pie(Plot p)
    {
        var data = p.Series[0];
        decimal total = data.Values.Sum()!.Value;
        int count = p.Categories.Length;
        int textWidth = p.Categories.Max(c => Width(c, _bold)) + data.Values.Max(v => Width(Value(v, p.Unit), _bold));
        string heading = data.Name + (p.Unit == "" ? "" : "  ·  " + p.Unit);
        int width = Math.Max(MinimumWidth, Math.Max(Width(heading, _label) + Margin * 2, 780 + textWidth));
        int height = Math.Max(660, 190 + 46 * count);
        int center = (height + 100) / 2;
        return Draw(width, height, g =>
        {
            Text(g, heading, _label, Theme.Muted, Margin, 117);
            float angle = -90;
            for (int c = 0; c < count; c++)
            {
                decimal fraction = data.Values[c]!.Value / total;
                float sweep = 360 * (float)fraction;
                bool selected = p.Categories[c] == p.Highlight;
                int y = center + 46 * c - 23 * (count - 1);
                int color = c % 8;
                using var brush = new SolidBrush(c < 8 ? _colors[color] : Color.FromArgb(152, _colors[color]));
                if (sweep > 0)
                {
                    g.FillPie(brush, Margin, center - 220, 440, 440, angle, sweep);
                    angle += sweep;
                }
                if (selected) Theme.Round(g, new Rectangle(530, y - 21, width - 566, 42), 8, Theme.Surface);
                g.FillEllipse(brush, 548, y - 9, 18, 18);
                Text(g, p.Categories[c], selected ? _bold : _label, Theme.Ink, 580, y);
                Text(g, Value(data.Values[c], p.Unit), _bold, Theme.Ink, width - Margin - 118, y, StringAlignment.Far);
                Text(g, (100 * fraction).ToString("0.#", CultureInfo.InvariantCulture) + "%", _small, Theme.Muted,
                    width - Margin, y, StringAlignment.Far);
            }
        });
    }
}
