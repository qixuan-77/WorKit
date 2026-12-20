using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorKit;

internal sealed record Series(string Name, decimal?[] Values);
internal sealed record Plot(string Title, string Palette, string Kind, string[] Categories,
    Series[] Series, string Unit, bool Estimated, string Highlight) : Chart(Title, Palette);
internal sealed record Node(string Id, string Label, string Group, bool Decision);
internal sealed record Edge(string From, string To, string Label);
internal sealed record Diagram(string Title, string Palette, bool Horizontal, Node[] Nodes, Edge[] Edges)
    : Chart(Title, Palette);

internal abstract record Chart(string Title, string Palette)
{
    private const string Invalid = "模型返回的图表数据格式有误，请重新生成或缩小选区。";
    private const string Uncertain = "无法可靠估算图中数据，请截取带完整刻度或数值标签的图表。";
    private const string Units = "数据单位不一致，请仅选择单位相同的指标。";

    public static Chart Parse(string json)
    {
        try
        {
            if (json.Length > 65536) throw new InvalidDataException(Invalid);
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
            var item = doc.RootElement;
            string kind = Text(item, "kind", 10);
            if (kind == "error")
                throw new InvalidDataException(Text(item, "reason", 20) switch
                {
                    "unreadable" => "未识别出清晰的数据或图形，请放大内容后重新截图。",
                    "mismatch" => "要求不明确或与截图不符，请说明需要的图表或指标。",
                    "uncertain" => Uncertain,
                    "units" => Units,
                    _ => Invalid
                });
            string title = Text(item, "title", 80, optional: true);
            string palette = Text(item, "palette", 10);
            if (palette is not ("teal" or "paper" or "blue" or "green" or "warm" or "purple"))
                throw new InvalidDataException(Invalid);
            if (kind == "flow") return ReadDiagram(item, title, palette);
            if (kind is not ("column" or "bar" or "line" or "grouped" or "pie"))
                throw new InvalidDataException(Invalid);
            return ReadPlot(item, kind, title, palette);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or OverflowException)
        {
            throw new InvalidDataException(Invalid);
        }
    }

    private static string Text(JsonElement item, string field, int limit, bool optional = false)
    {
        var value = (field == "" ? item : item.GetProperty(field)).GetString()?.Trim();
        if (value == null || !optional && value.Length == 0 || value.Length > limit || value.Any(char.IsControl))
            throw new InvalidDataException(Invalid);
        return value;
    }

    private static void Fields(JsonElement item, params string[] names)
    {
        if (item.EnumerateObject().Count() != names.Length || names.Any(n => !item.TryGetProperty(n, out _)))
            throw new InvalidDataException(Invalid);
    }

    private static decimal Number(JsonElement item)
    {
        // No culture conversion, thousands separators, rounding to zero or implicit unit conversion.
        if (!item.TryGetDecimal(out decimal value) || value < -1e15m || value > 1e15m ||
            decimal.Round(value, 10) != value || item.GetRawText().IndexOfAny(['e','E']) >= 0 ||
            item.GetRawText().Split('.').Skip(1).Any(fraction => fraction.Length > 10))
            throw new InvalidDataException("数值范围或精度无法安全绘制，请缩小数据范围。");
        return value;
    }

    private static Plot ReadPlot(JsonElement item, string kind, string title, string palette)
    {
        bool calibrated = item.TryGetProperty("ticks", out var axis);
        if (calibrated) Fields(item, "kind", "title", "palette", "source", "unit", "ticks", "categories", "series", "highlight");
        else Fields(item, "kind", "title", "palette", "source", "unit", "categories", "series", "highlight");
        string unit = Text(item, "unit", 16, true).Replace('％', '%');
        string source = Text(item, "source", 10);
        string highlight = Text(item, "highlight", 42, true);
        if (source is not ("table" or "text" or "labels" or "scale"))
            throw new InvalidDataException(Invalid);
        var categories = item.GetProperty("categories").EnumerateArray().Select(c => Text(c, "", 42)).ToArray();
        if (categories.Length is < 1 or > 48 || categories.Distinct().Count() != categories.Length ||
            highlight != "" && !categories.Contains(highlight))
            throw new InvalidDataException("分类过多、重复或与高亮项不匹配，请明确分类后重试。");

        var ticks = calibrated ? axis.EnumerateArray().Select(t =>
        {
            Fields(t, "value", "position");
            return (Value: Number(t.GetProperty("value")), Position: Number(t.GetProperty("position")));
        }).ToArray() : [];
        bool estimate = source == "scale";
        if (!estimate && ticks.Length != 0 || estimate && calibrated && ticks.Length is < 2 or > 25)
            throw new InvalidDataException(Uncertain);
        decimal ConvertPosition(decimal position)
        {
            decimal span = ticks[^1].Position - ticks[0].Position;
            decimal range = ticks[^1].Value - ticks[0].Value;
            if (Math.Abs(span) < 100 || range <= 0 || position is < 0 or > 1000)
                throw new InvalidDataException(Uncertain);
            decimal ratio = (position - ticks[0].Position) / span;
            if (ratio is < 0 or > 1) throw new InvalidDataException(Uncertain);
            return ticks[0].Value + ratio * range;
        }
        if (estimate && calibrated)
        {
            for (int i = 0; i < ticks.Length; i++)
            {
                decimal predicted = ConvertPosition(ticks[i].Position);
                if (i > 0 && (ticks[i - 1].Value >= ticks[i].Value ||
                    Math.Sign(ticks[i].Position - ticks[i - 1].Position) != Math.Sign(ticks[^1].Position - ticks[0].Position)) ||
                    Math.Abs(predicted - ticks[i].Value) > (ticks[^1].Value - ticks[0].Value) / 50)
                    throw new InvalidDataException(Uncertain);
            }
        }
        decimal? ReadValue(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Null) return null;
            decimal value = Number(element);
            if (!estimate || !calibrated) return value;
            decimal range = ticks[^1].Value - ticks[0].Value;
            int digits = Math.Clamp(2 - (int)Math.Floor(Math.Log10((double)range)), 0, 10);
            return Math.Round(ConvertPosition(value), digits, MidpointRounding.AwayFromZero);
        }
        var series = item.GetProperty("series").EnumerateArray().Select(s =>
        {
            Fields(s, "name", "values");
            string name = Text(s, "name", 42).Replace('％', '%');
            var suffix = Regex.Match(name, @"(?:[（(](?<unit>[^()（）]+)[）)]|(?<unit>[%‰]))$").Groups["unit"].Value;
            if (suffix.Length > 0 && suffix != unit && Regex.IsMatch(suffix, @"^(?:[%‰]|[千百亿万美人]*[元吨米人次个秒件份台户]|ms|kg|km|kWh|[GMK]?B)$"))
                throw new InvalidDataException(Units);
            var values = s.GetProperty("values").EnumerateArray().Select(ReadValue).ToArray();
            return new Series(name, values);
        }).ToArray();
        // Some vision models transpose a single measure into one named
        // singleton per category. Only combine an exact, ordered bijection.
        if (categories.Length > 1 && series.Select(s => s.Name).SequenceEqual(categories)
            && series.All(s => s.Values.Length == 1))
            series = [new Series(title.Length is > 0 and <= 42 ? title : "数值", series.Select(s => s.Values[0]).ToArray())];
        if (series.Any(s => s.Values.Length != categories.Length || s.Values.All(v => v == null)))
            throw new InvalidDataException("分类与数值未对齐或没有可用数值，请包含完整数据后重试。");
        if (series.Length is < 1 or > 8 || series.DistinctBy(s => s.Name).Count() != series.Length)
            throw new InvalidDataException("请使用 1 至 8 组名称不同的数据。");
        if (kind == "pie" && (series.Length != 1 || categories.Length > 16 ||
            series[0].Values.Any(v => v is null or < 0) || series[0].Values.Sum() <= 0))
            throw new InvalidDataException("饼图需要一个完整、非负且总和大于零的系列，最多 16 个分类。");
        return new(title, palette, kind, categories, series, unit, estimate, highlight);
    }

    private static Diagram ReadDiagram(JsonElement item, string title, string palette)
    {
        Fields(item, "kind", "title", "palette", "direction", "nodes", "edges");
        string direction = Text(item, "direction", 2);
        var nodes = item.GetProperty("nodes").EnumerateArray().Select(n =>
        {
            Fields(n, "id", "label", "group", "decision");
            return new Node(Text(n, "id", 32), Text(n, "label", 60), Text(n, "group", 36, true),
                n.GetProperty("decision").GetBoolean());
        }).ToArray();
        var edges = item.GetProperty("edges").EnumerateArray().Select(e =>
        {
            Fields(e, "from", "to", "label");
            return new Edge(Text(e, "from", 32), Text(e, "to", 32), Text(e, "label", 24, true));
        }).ToArray();
        var ids = nodes.Select(n => n.Id).ToHashSet();
        if (direction is not ("TB" or "LR") || nodes.Length is < 2 or > 40 || ids.Count != nodes.Length ||
            edges.Length > 64 || edges.Length == 0 && nodes.All(n => n.Group == "") ||
            edges.Distinct().Count() != edges.Length || edges.Any(e => !ids.Contains(e.From) || !ids.Contains(e.To)))
            throw new InvalidDataException("图中节点或连线不完整、重复或过多，请截取较小的完整关系图。");
        // Fold an unconnected group descriptor into the enclosure title.
        var headings = nodes.Where(n => (n.Id == n.Group || n.Label == n.Group) && !n.Decision &&
            nodes.Any(child => child != n && child.Group == n.Group && child.Label != n.Label) &&
            !edges.Any(e => e.From == n.Id || e.To == n.Id)).ToArray();
        if (headings.Length > 0)
        {
            if (headings.DistinctBy(n => n.Group).Count() != headings.Length) throw new InvalidDataException(Invalid);
            var groups = headings.ToDictionary(n => n.Group, n => n.Label);
            nodes = nodes.Except(headings)
                .Select(n => n with { Group = groups.GetValueOrDefault(n.Group, n.Group) }).ToArray();
            if (nodes.Length < 2) throw new InvalidDataException(Invalid);
        }
        return new(title, palette, direction == "LR", nodes, edges);
    }
}
