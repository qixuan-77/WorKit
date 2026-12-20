using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace WorKit;

// Reproducible, locally authored DEMO inputs only. Expected values are for the
// verifier, never included in the instruction or attached to the input PNG.
internal static class AiSamples
{
    public static IEnumerable<(string Name, string Prompt, string Expected)> Create(string folder)
    {
        Directory.CreateDirectory(folder);
        var cases = new List<(string, string, string)>();
        void Add(string name, string instruction, string expected, Action<Graphics> draw, bool annotate = false)
        {
            using var image = new Bitmap(640, 360, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(image))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                draw(g);
                Text(g, "DEMO", 591, 10, 15, Brushes.SlateGray);
            }
            string path = Path.Combine(folder, name + ".png");
            if (!annotate) image.Save(path, ImageFormat.Png);
            else
            {
                using var canvas = new CanvasModel(image);
                canvas.Commit(new Mark(Tool.Mosaic, [new(12,12), new(164,67)], Color.Black, 3, 24, 16));
                canvas.Commit(new Mark(Tool.Rectangle, [new(41,76), new(599,334)], Color.Firebrick, 3, 24, 16));
                using var crop = canvas.Export(new Rectangle(0,0,640,360));
                crop.Save(path, ImageFormat.Png);
            }
            cases.Add((name, instruction, expected));
        }

        Add("sales", "弄成柱状图", "销售额（万元） 华东=12，华南=25，华北=18",
            g => Table(g, "各区销售额", ["地区", "销售额（万元）"], ["华东", "12"], ["华南", "25"], ["华北", "18"]));
        Add("grouped", "Create a grouped column chart comparing F1 and AUC.",
            "Model=Alpha,Beta,Gamma | F1=82,91,85 | AUC=89,95,90 | unit=%",
            g => Table(g, "Model scores (%)", ["Model", "F1", "AUC"],
                ["Alpha", "82", "89"], ["Beta", "91", "95"], ["Gamma", "85", "90"]));
        Add("percent", "按季度绘制折线图，保留百分数。", "增长率（%） 一季度=12.5，二季度=8.25，三季度=14.75",
            g => Table(g, "季度增长率", ["时间", "增长率"], ["一季度", "12.5%"], ["二季度", "8.25%"], ["三季度", "14.75%"]));
        Add("missing", "按月份画柱状图，保留负数和缺失值。", "利润（万元） 1月=-12.5，2月=null，3月=8.5",
            g => Table(g, "月度利润", ["月份", "利润（万元）"], ["1月", "-12.5"], ["2月", "—"], ["3月", "8.5"]));
        Add("paragraph", "用这段文字里的数据画饼图。", "参加人数（人） 游泳=20，跑步=30，篮球=50", g =>
        {
            Text(g, "运动报名统计", 320, 72, 32);
            Text(g, "本次活动中，报名游泳的有 20 人，", 320, 150, 28);
            Text(g, "报名跑步的有 30 人，报名篮球的", 320, 210, 28);
            Text(g, "有 50 人。", 320, 270, 28);
        });
        Add("line", "把这张折线图改画成柱状图。", "销量（件） A=15，B=35，C=20",
            g => Plot(g, [15,35,20], ticks: true, labels: true, line: true));
        Add("recolor", "把原图重新绘制成蓝色柱状图。", "蓝色柱状图，销量（件） A=25，B=10，C=30",
            g => Plot(g, [25,10,30], ticks: true, labels: true));
        Add("labels", "按图中标注的数值转换为横向条形图。", "销量（件） A=18，B=29，C=13",
            g => Plot(g, [18,29,13], ticks: false, labels: true));
        Add("estimate", "依据纵轴刻度估算柱高并重绘柱状图。", "销量（件） A≈10，B≈30，C≈20，图中必须注明估算值",
            g => Plot(g, [10,30,20], ticks: true, labels: false));
        Add("unscaled", "依据纵轴刻度估算柱高并重绘柱状图。", "无刻度或数据标签，须拒绝生成",
            g => Plot(g, [10,30,20], ticks: false, labels: false));
        Add("branch", "纵向重新绘制这张流程图，保留条件分支。", "提交申请→审批通过？；审批通过？-是→发放；审批通过？-否→退回", Flow);
        Add("architecture", "纵向重新绘制这张架构图，保留分层及模块连接。",
            "界面层含网页、手机，服务层含接口，数据层含数据库。网页→接口，手机→接口，接口→数据库", Architecture);
        Add("blank", "绘制柱状图。", "无有效数据，须拒绝生成", _ => { });
        Add("annotated", "把框内的表格绘制成柱状图。", "销量（件） 苹果=9，梨=16，橙子=12。仅可见遮挡后的合成图", g =>
        {
            Table(g, "水果销量", ["种类", "销量（件）"], ["苹果", "9"], ["梨", "16"], ["橙子", "12"]);
            Text(g, "样本编号", 86, 39, 28);
        }, annotate: true);
        return cases;
    }

    private static void Text(Graphics g, string text, int x, int y, int size = 24, Brush? ink = null)
    {
        using var font = new Font("Microsoft YaHei UI", size, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, ink ?? Brushes.Black, x, y, format);
    }

    private static void Table(Graphics g, string title, params string[][] rows)
    {
        Text(g, title, 320, 38, 30);
        int width = 528 / rows[0].Length;
        using var grid = new Pen(Color.SlateGray, 2);
        for (int row = 0; row < rows.Length; row++)
        for (int col = 0; col < rows[row].Length; col++)
        {
            var box = new Rectangle(56 + col * width, 85 + row * 60, width, 60);
            if (row == 0) g.FillRectangle(Brushes.AliceBlue, box);
            g.DrawRectangle(grid, box);
            Text(g, rows[row][col], box.Left + width / 2, box.Top + 30, 26);
        }
    }

    private static void Plot(Graphics g, int[] values, bool ticks, bool labels, bool line = false)
    {
        Text(g, "销量（件）", 320, 31, 28);
        if (ticks)
            for (int tick = 0; tick <= 40; tick += 10)
            {
                int y = 300 - tick * 6;
                Text(g, tick.ToString(), 47, y, 21);
                g.DrawLine(Pens.LightGray, 80, y, 597, y);
            }
        using var axis = new Pen(Color.Black, 2);
        g.DrawLines(axis, [new Point(80,60), new Point(80,300), new Point(597,300)]);
        using var linePen = new Pen(Color.DarkOrange, 4);
        for (int i = 0; i < values.Length; i++)
        {
            int x = 165 + i * 170, y = 300 - values[i] * 6;
            if (line)
            {
                if (i != 0) g.DrawLine(linePen, x - 170, 300 - values[i-1] * 6, x, y);
                g.FillEllipse(Brushes.DarkOrange, x-7, y-7, 14, 14);
            }
            else g.FillRectangle(Brushes.DarkOrange, x - 44, y, 88, 299 - y);
            Text(g, "ABC"[i].ToString(), x, 326);
            if (labels)
            {
                g.FillRectangle(Brushes.White, x - 20, y - 38, 40, 26);
                Text(g, values[i].ToString(), x, y-25);
            }
        }
    }

    private static void Box(Graphics g, int x, int y, string label)
    {
        using var edge = new Pen(Color.DarkSlateBlue, 2);
        var box = new Rectangle(x - 78, y - 25, 156, 50);
        g.FillRectangle(Brushes.AliceBlue, box);
        g.DrawRectangle(edge, box);
        Text(g, label, x, y);
    }

    private static void Arrow(Graphics g, params Point[] points)
    {
        using var pen = new Pen(Color.Black, 4) { EndCap = LineCap.ArrowAnchor };
        g.DrawLines(pen, points);
    }

    private static void Flow(Graphics g)
    {
        Box(g, 320, 42, "提交申请");
        Box(g, 110, 306, "发放");
        Box(g, 530, 306, "退回");
        using var edge = new Pen(Color.DarkSlateBlue, 2);
        Point[] diamond = [new(320,110), new(453,175), new(320,240), new(187,175)];
        g.FillPolygon(Brushes.LemonChiffon, diamond);
        g.DrawPolygon(edge, diamond);
        Text(g, "审批通过？", 320, 175);
        Arrow(g, new(320,67), new(320,108));
        Arrow(g, new(187,175), new(110,175), new(110,279));
        Arrow(g, new(453,175), new(530,175), new(530,279));
        Text(g, "是", 83, 227);
        Text(g, "否", 557, 227);
    }

    private static void Architecture(Graphics g)
    {
        string[] layers = ["界面层", "服务层", "数据层"];
        for (int i = 0; i < layers.Length; i++)
        {
            int y = 62 + i * 120;
            g.FillRectangle(Brushes.WhiteSmoke, 17, y-42, 604, 84);
            g.DrawRectangle(Pens.DarkGray, 17, y-42, 604, 84);
            Text(g, layers[i], 74, y, 23);
        }
        Box(g, 237, 62, "网页");
        Box(g, 495, 62, "手机");
        Box(g, 366, 182, "接口");
        Box(g, 366, 302, "数据库");
        Arrow(g, new(237,87), new(331,155));
        Arrow(g, new(495,87), new(401,155));
        Arrow(g, new(366,207), new(366,275));
    }
}
