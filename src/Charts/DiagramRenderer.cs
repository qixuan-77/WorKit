using System.Drawing.Drawing2D;
using System.Globalization;

namespace WorKit;

internal sealed partial class ChartCanvas
{
    // Integer layout grid keeps node centers, connector ports and text obstacles aligned.
    private const int Grid = 12;

    private static Rectangle Pixels(Rectangle r) =>
        new(r.X * Grid, r.Y * Grid, r.Width * Grid, r.Height * Grid);

    private static Point Pixels(Point p) => new(p.X * Grid, p.Y * Grid);

    private string[] Wrap(string label, int width, Font font)
    {
        var lines = new List<string>();
        string line = "";
        var elements = StringInfo.GetTextElementEnumerator(label);
        while (elements.MoveNext())
        {
            string glyph = elements.GetTextElement();
            if (Width(line + glyph, font) > width)
            {
                lines.Add(line);
                line = "";
            }
            line += glyph;
        }
        lines.Add(line);
        return lines.ToArray();
    }

    // Lay out each containment group first, then pack those groups as single vertices.
    // For a cycle, choose a vertex with few remaining predecessors for the next rank;
    // the actual edges (including back edges) are never removed from the drawing.
    private static Dictionary<string, Rectangle> Arrange(Dictionary<string, Size> sizes,
        Edge[] links, bool horizontal)
    {
        var left = sizes.Keys.ToHashSet();
        var layers = new List<string[]>();
        while (left.Count != 0)
        {
            int Incoming(string id) => links.Count(e => e.To == id && left.Contains(e.From) && e.From != e.To);
            string[] layer = sizes.Keys.Where(k => left.Contains(k) && Incoming(k) == 0).ToArray();
            if (layer.Length == 0) layer = [left.MinBy(Incoming)!];
            layers.Add(layer);
            left.ExceptWith(layer);
        }

        int Major(string key) => horizontal ? sizes[key].Width : sizes[key].Height;
        int Cross(string key) => horizontal ? sizes[key].Height : sizes[key].Width;
        int Across(string[] layer) => layer.Sum(Cross) + 8 * (layer.Length - 1);
        int breadth = layers.Max(Across);
        int along = 0;
        var boxes = new Dictionary<string, Rectangle>();
        foreach (var layer in layers)
        {
            int depth = layer.Max(Major);
            int across = (breadth - Across(layer)) / 2;
            foreach (string key in layer)
            {
                int at = along + (depth - Major(key)) / 2;
                boxes[key] = new(horizontal ? new Point(at, across) : new Point(across, at), sizes[key]);
                across += Cross(key) + 8;
            }
            along += depth + 8;
        }
        return boxes;
    }

    public Bitmap Flow(Diagram diagram, CancellationToken token)
    {
        var labels = diagram.Nodes.ToDictionary(n => n.Id, n => Wrap(n.Label, 334, _bold));
        var groupKeys = diagram.Nodes.ToDictionary(n => n.Id, n => n.Group == "" ? ":" + n.Id : "#" + n.Group);
        var groups = new Dictionary<string, Size>();
        var nodeBoxes = new Dictionary<string, Rectangle>();
        foreach (var group in diagram.Nodes.GroupBy(n => groupKeys[n.Id]))
        {
            var sizes = group.ToDictionary(n => n.Id, n =>
            {
                int width = labels[n.Id].Max(t => Width(t, _bold)) + 48;
                int height = labels[n.Id].Length * 34 + 34;
                int unit = n.Decision ? Grid : 2 * Grid;
                return new Size(2 * Math.Max(9, (width + unit - 1) / unit),
                    2 * Math.Max(4, (height + unit - 1) / unit));
            });
            var packed = Arrange(sizes, diagram.Edges, diagram.Horizontal);
            string name = group.First().Group;
            int width = packed.Values.Max(b => b.Right);
            int height = packed.Values.Max(b => b.Bottom);
            int full = name == "" ? width : Math.Max(width + 8, 8 + 2 * ((Width(name, _bold) + 23) / 24));
            groups[group.Key] = new(full, name == "" ? height : height + 11);
            foreach (var (key, rect) in packed)
            {
                var r = rect;
                r.Offset((full - width) / 2, name == "" ? 0 : 7);
                nodeBoxes[key] = r;
            }
        }
        var groupLinks = diagram.Edges.Select(e => new Edge(groupKeys[e.From], groupKeys[e.To], "")).ToArray();
        var bounds = Arrange(groups, groupLinks, diagram.Horizontal);
        int totalWidth = bounds.Values.Max(b => b.Right);
        int widthCells = Math.Max((MinimumWidth + Grid - 1) / Grid, totalWidth + 16);
        int heightCells = Math.Max(40, bounds.Values.Max(b => b.Bottom) + 24);
        var offset = new Point((widthCells - totalWidth) / 2, 16);
        foreach (string key in groups.Keys)
        {
            var box = bounds[key];
            box.Offset(offset);
            bounds[key] = box;
        }
        foreach (var node in diagram.Nodes)
        {
            var box = nodeBoxes[node.Id];
            box.Offset(bounds[groupKeys[node.Id]].Location);
            nodeBoxes[node.Id] = box;
        }
        return Draw(widthCells * Grid, heightCells * Grid, g =>
        {
            var router = new ConnectorRouter(widthCells, heightCells, token);
            foreach (var (key, box) in bounds.Where(b => b.Key[0] == '#'))
            {
                var area = Pixels(box);
                Theme.Round(g, area, 16, Theme.Surface);
                using var outline = new Pen(Theme.Line, 2);
                g.DrawRoundedRectangle(outline, area, new Size(16, 16));
                Text(g, key[1..], _bold, Theme.Ink, area.Left + 22, area.Top + 32);
                int cells = 2 + (Width(key[1..], _bold) + 11) / Grid;
                router.Block(new Rectangle(box.X + 1, box.Y + 1, cells, 3));
            }
            foreach (var node in diagram.Nodes)
            {
                var box = nodeBoxes[node.Id];
                router.Block(box);
                var rect = Pixels(box);
                int x = rect.X + rect.Width / 2, y = rect.Y + rect.Height / 2;
                using var outline = new Pen(_colors[0], 3);
                using var paper = new SolidBrush(Color.FromArgb(22, _colors[0]));
                if (node.Decision)
                {
                    Point[] diamond = [new(x, rect.Top), new(rect.Right, y), new(x, rect.Bottom), new(rect.Left, y)];
                    g.FillPolygon(paper, diamond);
                    g.DrawPolygon(outline, diamond);
                }
                else
                {
                    g.FillRoundedRectangle(paper, rect, new Size(14, 14));
                    g.DrawRoundedRectangle(outline, rect, new Size(14, 14));
                }
                string[] lines = labels[node.Id];
                for (int i = 0; i < lines.Length; i++)
                    Text(g, lines[i], _bold, Theme.Ink, x, y + 34 * i - 17 * (lines.Length - 1), StringAlignment.Center);
            }
            using var arrow = new AdjustableArrowCap(4.8f, 5, true);
            using var pen = new Pen(Theme.Muted, 3) { CustomEndCap = arrow, LineJoin = LineJoin.Round };
            foreach (var edge in diagram.Edges)
            {
                var points = router.Route(nodeBoxes[edge.From], nodeBoxes[edge.To]);
                g.DrawLines(pen, points.Select(Pixels).ToArray());
                if (edge.Label.Length == 0) continue;
                string[] lines = Wrap(edge.Label, 180, _small);
                int w = 2 + (lines.Max(t => Width(t, _small)) + Grid - 1) / Grid;
                var place = Pixels(router.Caption(points, w, 1 + 2 * lines.Length));
                Theme.Round(g, place, 8, Color.White);
                for (int i = 0; i < lines.Length; i++)
                    Text(g, lines[i], _small, Theme.Ink, place.X + place.Width / 2, place.Y + 18 + 24 * i, StringAlignment.Center);
            }
        });
    }
}
