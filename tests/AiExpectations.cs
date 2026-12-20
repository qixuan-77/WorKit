namespace WorKit;

// Independent reference values. Never used by the engine, request or renderer.
internal static class AiExpectations
{
    public static bool Matches(string name, Chart chart)
    {
        bool Values(string kind, string unit, string[] categories, params decimal?[][] expected)
        {
            if (chart is not Plot plot || plot.Kind != kind || plot.Unit != unit ||
                plot.Estimated != (name == "estimate") || !plot.Categories.SequenceEqual(categories) ||
                plot.Series.Length != expected.Length) return false;
            for (int s = 0; s < expected.Length; s++)
            for (int i = 0; i < categories.Length; i++)
            {
                var actual = plot.Series[s].Values[i];
                if (plot.Estimated && actual is decimal a && expected[s][i] is decimal b && Math.Abs(a - b) <= 0.5m)
                    continue;
                if (actual != expected[s][i]) return false;
            }
            return true;
        }

        bool Links(params (string From, string To, string Label)[] edges)
        {
            if (chart is not Diagram { Horizontal: false } diagram || diagram.Nodes.Length != 4 ||
                diagram.Edges.Length != edges.Length) return false;
            var labels = diagram.Nodes.ToDictionary(n => n.Id, n => n.Label);
            return diagram.Edges.Select(e => (labels[e.From], labels[e.To], e.Label)).ToHashSet().SetEquals(edges);
        }
        string[] abc = ["A", "B", "C"];
        return name switch
        {
            "sales" => Values("column", "万元", ["华东","华南","华北"], [12,25,18]),
            "grouped" => Values("grouped", "%", ["Alpha","Beta","Gamma"], [82,91,85], [89,95,90]) &&
                ((Plot)chart).Series.Select(s => s.Name).SequenceEqual(["F1", "AUC"]),
            "percent" => Values("line", "%", ["一季度","二季度","三季度"], [12.5m,8.25m,14.75m]),
            "missing" => Values("column", "万元", ["1月","2月","3月"], [-12.5m,null,8.5m]),
            "paragraph" => Values("pie", "人", ["游泳","跑步","篮球"], [20,30,50]),
            "line" => Values("column", "件", abc, [15,35,20]),
            "recolor" => chart.Palette == "blue" && Values("column", "件", abc, [25,10,30]),
            "labels" => Values("bar", "件", abc, [18,29,13]),
            "estimate" => Values("column", "件", abc, [10,30,20]),
            "branch" => Links(("提交申请","审批通过？",""), ("审批通过？","发放","是"), ("审批通过？","退回","否")) &&
                ((Diagram)chart).Nodes.Single(n => n.Decision).Label == "审批通过？",
            "architecture" => Links(("网页","接口",""), ("手机","接口",""), ("接口","数据库","")) &&
                ((Diagram)chart).Nodes.All(n => n.Group == n.Label switch
                {
                    "网页" or "手机" => "界面层", "接口" => "服务层", "数据库" => "数据层", _ => null
                }),
            "annotated" => Values("column", "件", ["苹果","梨","橙子"], [9,16,12]),
            _ => false
        };
    }
}
