namespace WorKit;

internal static class Program
{
    [STAThread]
    public static int Main()
    {
        int errors = 0;
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        foreach (Action run in new Action[] { ShellTests.Run, EditingTests.Run, ScreenLayout, Output,
                     Toolbar, OcrTests.Run, RuntimePaths })
        {
            var name = run.Method.DeclaringType!.Name + "." + run.Method.Name;
            try { run(); Console.WriteLine("PASS " + name); }
            catch (Exception ex) { errors++; Console.Error.WriteLine("FAIL " + name + " " + ex); }
        }
        return errors;
    }

    private static void RuntimePaths()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var modules = process.Modules.Cast<System.Diagnostics.ProcessModule>().ToArray();
        foreach (string name in new[] { "WorKit.dll", "coreclr.dll", "onnxruntime.dll", "Microsoft.ML.OnnxRuntime.dll" })
        {
            var path = name switch
            {
                "WorKit.dll" => typeof(OcrEngine).Assembly.Location,
                "Microsoft.ML.OnnxRuntime.dll" => typeof(Microsoft.ML.OnnxRuntime.OrtEnv).Assembly.Location,
                _ => modules.Single(m => name.Equals(m.ModuleName, StringComparison.OrdinalIgnoreCase)).FileName
            };
            if (!Path.Combine(AppContext.BaseDirectory, name).Equals(path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unexpected module: {path}");
            Console.WriteLine($"Loaded locally: {name}");
        }
        foreach (var module in modules.Where(m => m.ModuleName.StartsWith("msvcp140", StringComparison.OrdinalIgnoreCase) ||
            m.ModuleName.StartsWith("vcruntime140", StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine($"System dependency: {module.FileName} {module.FileVersionInfo.FileVersion}");
    }

    private static void Toolbar()
    {
        using var surface = new Bitmap(960, 580);
        using var canvas = new CanvasModel(surface);
        using var g = Graphics.FromImage(surface);
        g.Clear(Color.FromArgb(41,56,78));
        var bar = new EditBar();
        foreach (int tool in new[] {0, 4, 6, 5})
        {
            int y = tool switch { 0 => 0, 4 => 65, 6 => 166, _ => 267 };
            bar.Choose(tool);
            bar.Arrange(new Display(new Rectangle(0,y,960,580),1), new Rectangle(0,y,520,6));
            bar.Paint(g,canvas);
        }
        bar.Arrange(new Display(new Rectangle(0,370,960,210),1.75f), new Rectangle(0,370,899,6));
        bar.Paint(g,canvas);
        surface.Save(Path.Combine(AppContext.BaseDirectory, $"toolbar-{Guid.NewGuid():N}.png"),
            System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void ScreenLayout()
    {
        Display[] screens = [new(new Rectangle(0, -1440, 2560, 1440), 1.5f),
            new(new Rectangle(0, 0, 1920, 1080), 1), new(new Rectangle(-1080, 0, 1080, 1920), 2)];
        var bar = new EditBar();
        foreach (var screen in screens)
        {
            var desktop = Rectangle.FromLTRB(-1080,-1440,2560,1920);
            var corner = Desktop.Endpoint(new Point(2559,-1),desktop,screens);
            var seam = Desktop.Endpoint(new Point(1200,-1),desktop,screens);
            var top = Desktop.Endpoint(new Point(0,-1440),desktop,screens);
            if (seam.Y != -1 || Geometry.Between(corner,top) != screens[0].Area)
                throw new Exception("Reverse selection lost a physical edge or snapped at the seam");
            foreach (var p in new[] { screen.Area.Location, new Point(screen.Area.Right - 1, screen.Area.Bottom - 1) })
            {
                if (Desktop.Nearest(screens,p) != screen) throw new Exception("DPI monitor mismatch");
                foreach (var region in new[] {new Rectangle(p,new Size(1,1)), screen.Area, new Rectangle(-540,-540,1800,1600)})
                    for (int tool = 0; tool < 7; tool++)
                    {
                        bar.Choose(tool);
                        bar.Arrange(screen, region);
                        if (!screen.Area.Contains(bar.Bounds)) throw new Exception("Toolbar overflow");
                    }
            }
        }
    }

    private static void Output()
    {
        using var source = new Bitmap(330, 154);
        using (Graphics g = Graphics.FromImage(source)) g.Clear(Color.SlateBlue);
        using var canvas = new CanvasModel(source);
        canvas.Commit(new Mark(Tool.Rectangle,[new(8,8),new(108,52)],Color.White,3,22,14));
        using var crop = canvas.Export(new Rectangle(3,4,143,65));
        string path = Path.Combine(AppContext.BaseDirectory, $"output-{Guid.NewGuid():N}.png");
        Outputs.SavePng(crop,path);
        using var decoded = new Bitmap(path);
        if (crop.Size != decoded.Size) throw new Exception("PNG dimensions");
        for (int y = 0; y < crop.Height; y++)
            for (int x = 0; x < crop.Width; x++)
                if (crop.GetPixel(x,y) != decoded.GetPixel(x,y)) throw new Exception("PNG pixel mismatch");
        bool failed = false;
        try { Outputs.SavePng(crop, path + "/missing/test.png"); }
        catch (IOException) { failed = true; }
        if (!failed) throw new Exception("Invalid save accepted");
    }
}
