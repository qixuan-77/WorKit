namespace WorKit;

// Real OCR on synthetic, known DEMO inputs. Predicted series here are test
// arguments, never substitutes for the model in the --ai-real acceptance run.
internal static class ChartEvidenceTests
{
    public static void Run()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, $"chart-evidence-{Guid.NewGuid():N}");
        _ = AiSamples.Create(folder).ToArray();

        Plot Read(string name, string source, string unit, params decimal?[] values)
        {
            using var image = new Bitmap(Path.Combine(folder, name + ".png"));
            var chart = new Plot("DEMO", "teal", "column", ["A", "B", "C"],
                [new Series("DEMO", values)], unit, source == "scale", "");
            return ChartEvidence.Check(image, chart, source, default);
        }

        void Reject(string name, string source, string unit, params decimal?[] values)
        {
            try { Read(name, source, unit, values); }
            catch (InvalidDataException) { return; }
            throw new Exception($"Unsupported {name}/{source} readings accepted");
        }

        Plot estimated = Read("estimate", "scale", "件", 10.5m, 30, 20);
        if (!estimated.Estimated || !estimated.Series[0].Values.SequenceEqual(new decimal?[] { 10, 30, 20 }))
            throw new Exception("Bar heights must be measured against OCR tick positions");
        Reject("estimate", "labels", "件", 10, 30, 20); // only tick text is printed
        Reject("estimate", "table", "件", 10, 30, 20);
        Reject("estimate", "scale", "件", 30, 10, 20); // model associated the wrong categories
        Reject("unscaled", "scale", "件", 10, 30, 20);
        Reject("blank", "table", "", 10, 30, 20);
        Read("recolor", "labels", "件", 25, 10, 30);
        Reject("recolor", "labels", "件", 25, 30, 10);
        var line = Read("line", "labels", "件", 15, 35, 20);
        Reject("line", "labels", "件", 35, 15, 20);
        // A requested sort changes category order, never the category/value pairing.
        using (var image = new Bitmap(Path.Combine(folder, "line.png")))
        {
            var sorted = line with { Categories = ["B", "C", "A"], Series = [new Series("DEMO", [35, 20, 15])] };
            if (ChartEvidence.Check(image, sorted, "labels", default) != sorted)
                throw new Exception("A correctly sorted series must retain the requested order and exact values");
        }
        if (Read("line", "scale", "件", 15, 35, 20).Estimated)
            throw new Exception("Explicit category-aligned labels have priority over estimated values");
        if (Read("labels", "scale", "件", 18, 29, 13).Estimated)
            throw new Exception("Explicit labels do not require axis ticks");
        Reject("line", "scale", "件", 35, 15, 20);
        Read("missing", "table", "万元", -12.5m, null, 8.5m);
        Reject("missing", "table", "万元", 12.5m, null, 8.5m);
        Read("percent", "table", "%", 12.5m, 8.25m, 14.75m);
        Reject("percent", "table", "%", 125, 8.25m, 14.75m);
        Reject("percent", "table", "", 12.5m, 8.25m, 14.75m);
    }
}
