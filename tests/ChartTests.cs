using System.Text.Json;

namespace WorKit;

// DEMO structured outputs exercise the renderer and guards, not the language model.
internal static class ChartTests
{
    private const string Table = """
        {"kind":"grouped","title":"DEMO · 各区域同比增长率","palette":"paper","source":"table","unit":"%",
        "ticks":[],"categories":["华东","华南","西南","华北"],"series":[
        {"name":"销售额","values":[12.05,-8.4,null,26]},
        {"name":"订单数","values":[7.4,4.2,14.3,24.6]}],"highlight":"华北"}
        """;

    private const string Scale = """
        {"kind":"column","title":"DEMO · 月度产量","palette":"teal","source":"scale","unit":"吨",
        "ticks":[{"value":0,"position":900},{"value":20,"position":500},{"value":40,"position":100}],
        "categories":["三月","四月","五月"],"series":[{"name":"产量","values":[590,450,230]}],"highlight":""}
        """;

    private const string Flow = """
        {"kind":"flow","title":"DEMO · 申请审批流程","palette":"teal","direction":"TB","nodes":[
        {"id":"a","label":"提交申请","group":"","decision":false},
        {"id":"b","label":"审核通过？","group":"","decision":true},
        {"id":"c","label":"归档","group":"","decision":false},
        {"id":"d","label":"补充材料","group":"","decision":false}],"edges":[
        {"from":"a","to":"b","label":""},{"from":"b","to":"c","label":"是"},
        {"from":"b","to":"d","label":"否"},{"from":"d","to":"a","label":"重新提交"}]}
        """;

    private const string Architecture = """
        {"kind":"flow","title":"DEMO · 平台模块","palette":"blue","direction":"LR","nodes":[
        {"id":"1","label":"桌面客户端","group":"用户端","decision":false},
        {"id":"2","label":"网关","group":"服务层","decision":false},
        {"id":"3","label":"用户服务","group":"服务层","decision":false},
        {"id":"4","label":"检索服务","group":"服务层","decision":false},
        {"id":"5","label":"数据库","group":"存储层","decision":false}],"edges":[
        {"from":"1","to":"2","label":"HTTPS"},{"from":"2","to":"3","label":""},
        {"from":"2","to":"4","label":""},{"from":"3","to":"5","label":"读写"},
        {"from":"4","to":"5","label":"只读"}]}
        """;

    public static void Run()
    {
        using var sample = new Bitmap(10, 10);
        var request = ChartGenerator.Request(sample, "绘制柱状图");
        using var grammar = JsonDocument.Parse(request.JsonSchema!);
        if (request.Image != sample || grammar.RootElement.GetProperty("anyOf").GetArrayLength() != 3)
            throw new Exception("Missing image or chart grammar");
        var table = (Plot)Chart.Parse(Table);
        if (table.Estimated || table.Unit != "%" || table.Categories[1] != "华南" ||
            !table.Series[0].Values.SequenceEqual(new decimal?[] { 12.05m, -8.4m, null, 26 }))
            throw new Exception("Decimal, sign, percent or missing value changed");
        var estimate = (Plot)Chart.Parse(Scale);
        if (!estimate.Estimated || !estimate.Series[0].Values.SequenceEqual(new decimal?[] { 15.5m, 22.5m, 33.5m }))
            throw new Exception("Tick calibration failed");
        var diagram = (Diagram)Chart.Parse(Flow);
        var duplicateTitle = Architecture.Replace("{\"id\":\"1\",",
            "{\"id\":\"client\",\"label\":\"用户端\",\"group\":\"用户端\",\"decision\":false},{\"id\":\"1\",");
        var normalized = (Diagram)Chart.Parse(duplicateTitle);
        var original = (Diagram)Chart.Parse(Architecture);
        if (!normalized.Nodes.SequenceEqual(original.Nodes) || !normalized.Edges.SequenceEqual(original.Edges))
            throw new Exception("Unconnected duplicate layer heading was drawn as a module");
        if (diagram.Horizontal || !diagram.Nodes[1].Decision || diagram.Edges[2] != new Edge("b", "d", "否") ||
            ((Diagram)Chart.Parse(Architecture)).Nodes[3].Group != "服务层")
            throw new Exception("Node, containment, direction or branch changed");

        Reject(Table.Replace("-8.4", "\"-8.4%\""));
        Reject(Table.Replace("销售额", "销售额（万元）"));
        Reject(Table.Replace("12.05", "1e50"));
        Reject(Table.Replace("12.05", "12.05.5"));
        Reject(Table.Replace("12.05,", ""));
        Reject(Table.Replace("华东", "华南"));
        Reject(Table.Replace("grouped", "pie"));
        Reject(Table.Replace("grouped", "script"));
        Reject(Table.Replace("\"unit\"", "\"unit\":\"%\",\"unit\""));
        Reject(Scale.Replace("500", "600")); // inconsistent tick spacing
        Reject(Scale.Replace("230", "20"));  // extrapolation
        Reject(Scale.Replace("scale", "labels"));
        Reject(Flow.Replace("\"to\":\"b\"", "\"to\":\"x\""));
        Reject(Flow.Replace("\"id\":\"a\"", "\"id\":\"d\""));
        Reject("""{"kind":"error","reason":"uncertain"}""");
        Reject("""{"kind":"error","reason":"unreadable"}""");
        Reject("""{"kind":"error","reason":"mismatch"}""");

        foreach (var (_, json) in Fixtures())
        {
            using var image = ChartGenerator.Render(json);
            if (image.Width < 800 || image.Height < 400) throw new Exception("Invalid chart dimensions");
            if (json == Scale && image.GetPixel(image.Width - 130, 40).ToArgb() != Theme.Rose.ToArgb())
                throw new Exception("Estimate warning not present on exported image");
        }
    }

    internal static IEnumerable<(string, string)> Fixtures()
    {
        yield return ("grouped", Table);
        yield return ("bar", Table.Replace("grouped", "bar"));
        yield return ("line", Table.Replace("grouped", "line"));
        yield return ("column", Scale);
        yield return ("pie", Scale.Replace("column", "pie"));
        yield return ("flow", Flow);
        yield return ("architecture", Architecture);
    }

    private static void Reject(string json)
    {
        try { Chart.Parse(json); }
        catch (InvalidDataException) { return; }
        throw new Exception("Unexpected acceptance of invalid data");
    }
}
