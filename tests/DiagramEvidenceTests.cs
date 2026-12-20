using System.Text.Json;

namespace WorKit;

internal static class DiagramEvidenceTests
{
    public static void Run()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, $"diagram-evidence-{Guid.NewGuid():N}");
        _ = AiSamples.Create(folder).ToArray();
        using var image = new Bitmap(Path.Combine(folder, "architecture.png"));

        // DEMO shape observed in the second model run. Build structural
        // membership separately from actual business edges, independent of IDs.
        (string Layer, string[] Components)[] rows =
            [("界面层", ["网页", "手机"]), ("服务层", ["接口"]), ("数据层", ["数据库"])];
        Node[] headings = rows.Select((r, i) => new Node($"row-{i}", r.Layer, "分层", false)).ToArray();
        Node[] members = rows.SelectMany(r => r.Components).Select((label, i) =>
            new Node($"component-{i}", label, "模块", false)).ToArray();
        Edge[] links = members.Select(n => new Edge(headings[Array.FindIndex(rows,
            row => row.Components.Contains(n.Label))].Id, n.Id, "")).ToArray();
        Edge[] business = [new(members[0].Id, members[2].Id, ""), new(members[1].Id, members[2].Id, ""),
            new(members[2].Id, members[3].Id, "")];
        var json = JsonSerializer.Serialize(new
        {
            kind = "flow", title = "DEMO", palette = "blue", direction = "TB",
            nodes = headings.Concat(members), edges = business.Concat(links)
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var original = (Diagram)Chart.Parse(json);
        var result = DiagramEvidence.Check(image, original, default);
        if (!result.Nodes.Select(n => n.Label).SequenceEqual(members.Select(n => n.Label)) ||
            !result.Nodes.Select(n => n.Group).SequenceEqual(rows.SelectMany(r => r.Components.Select(_ => r.Layer))) ||
            !result.Edges.SequenceEqual(business))
            throw new Exception("DEMO layer containment or original business connections lost");

        void Unchanged(Bitmap source, Diagram diagram)
        {
            if (!ReferenceEquals(DiagramEvidence.Check(source, diagram, default), diagram))
                throw new Exception("Unconfirmed containment changed the graph");
        }
        Unchanged(image, original with { Edges = [.. business, .. links.Skip(1)] });
        Unchanged(image, original with { Edges = [.. business, links[0] with { Label = "命令" }, .. links.Skip(1)] });
        Unchanged(image, original with { Edges = [.. business, links[0] with { From = headings[1].Id }, .. links.Skip(1)] });
        using var blank = new Bitmap(Path.Combine(folder, "blank.png"));
        Unchanged(blank, original);
        using var connected = (Bitmap)image.Clone();
        using (var g = Graphics.FromImage(connected))
        using (var pen = new Pen(Color.Black, 4) { EndCap = System.Drawing.Drawing2D.LineCap.ArrowAnchor })
            g.DrawLine(pen, 110, 62, 158, 62);
        Unchanged(connected, original);
    }
}
