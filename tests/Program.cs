namespace WorKit;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--ai-isolated", var profile, var fixtures])
            return AiIsolated.Run(profile, fixtures);
        if (args is ["--ai-demo-desktop", var demoProfile, var samples])
            return AiIsolated.RunDesktop(demoProfile, samples);
        if (args is ["--ai-desktop-worker", var desktop])
            return AiIsolated.Worker(desktop);
        if (args is ["--ai-install-replay", var source, var target])
            return Task.Run(() => AiInstallReplay.RunAsync(source, target)).GetAwaiter().GetResult();
        if (args is ["--ai-install-resume", var cache, var fresh])
            return Task.Run(() => AiInstallReplay.ResumeAsync(cache, fresh)).GetAwaiter().GetResult();
        if (args is ["--ai-lifetime", var modelRoot])
            return Task.Run(() => AiVerification.LifetimeAsync(modelRoot)).GetAwaiter().GetResult();
        int errors = 0;
        if (args is ["--binding"]) Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args is ["--ai-real", var root, var report, ..])
            return Task.Run(() => AiVerification.RunAsync(root, report, args.Skip(3).ToArray())).GetAwaiter().GetResult();
        if (args is ["--binding"]) return BindingTests.Run();
        if (args is ["--render"]) { InterfaceTests.Run(); return 0; }
        foreach (Action run in new Action[] { ShellTests.Run, HistoryTests.Run, ClipboardIoTests.Run,
                     LayoutTests.Run, InterfaceTests.Run, EditingTests.Run, ScreenLayout, Output,
                     Toolbar, CopySelection, PinGeometryTests.Run, OcrTests.Run, RuntimePaths,
                     AiServiceTests.Run, AiSettingsTests.Run, AiCaptureTests.Run, ChartTests.Run, ChartEvidenceTests.Run,
                     DiagramEvidenceTests.Run })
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
        VerifyToolbarTargets();
        using var surface = new Bitmap(960, 580);
        using var canvas = new CanvasModel(surface);
        using var g = Graphics.FromImage(surface);
        g.Clear(Color.FromArgb(41,56,78));
        var bar = new EditBar();
        foreach (int tool in new[] {0, 4, 6, 5})
        {
            int y = tool switch { 0 => 0, 4 => 65, 6 => 166, _ => 267 };
            bar.Choose(tool);
            bar.Arrange(new Display(new Rectangle(0,y,960,580),1), new Rectangle(0,y,556,6));
            if (tool == 4) bar.Track(new Point(bar.Bounds.X + 477, bar.Bounds.Y + 23));
            bar.Paint(g,canvas);
        }
        bar.Arrange(new Display(new Rectangle(0,370,960,210),1.75f), new Rectangle(0,370,951,6));
        bar.Paint(g,canvas);
        surface.Save(Path.Combine(AppContext.BaseDirectory, $"toolbar-{Guid.NewGuid():N}.png"),
            System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void VerifyToolbarTargets()
    {
        int[] centers = [24,60,96,132,168,204,240,283,319,362,398,441,477,513,549];
        string[] actions = ["取消 Esc", "浮窗并复制", "请先在设置中下载 AI 模型", "复制图片 Ctrl+C"];
        var bar = new EditBar();
        foreach (var dpi in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f })
        foreach (var tool in new[] { Tool.Select, Tool.Pen, Tool.Text, Tool.Mosaic })
        {
            int Px(int value) => (int)Math.Round(value * dpi);
            Point At(int x, int y) => new(bar.Bounds.Left + Px(x), bar.Bounds.Top + Px(y));
            bar.Choose((int)tool);
            var area = new Rectangle(-1920,-1080,1920,1080);
            bar.Arrange(new Display(area,dpi), area);
            if (bar.Bounds.Size != new Size(Px(574), Px(tool == Tool.Select ? 46 : 84)))
                throw new Exception($"Wrong toolbar size at {dpi}x");
            for (int i = 0; i < centers.Length; i++)
            {
                var start = At(centers[i] - 18, 23);
                var end = At(centers[i] + 18, 23);
                if (bar.Hit(start) != i || bar.Hit(new Point(end.X - 1,end.Y)) != i ||
                    !bar.Track(At(centers[i],23)) || bar.Hover != i || bar.Hint.Length == 0 ||
                    (i >= 11 && bar.Hint != actions[i-11]))
                    throw new Exception($"Toolbar target {i} at {dpi}x");
            }
            if (!bar.Track(bar.Bounds.Location) || bar.Hint.Length != 0)
                throw new Exception("Hover persisted outside buttons");
            for (int i = 0; i < 8; i++)
                if (bar.Hit(At(24 + 32*i,62)) != (tool is Tool.Select or Tool.Mosaic ? -1 : 20+i))
                    throw new Exception($"Color target {i} for {tool} at {dpi}x");
            for (int i = 0; i < 4; i++)
                if (bar.Hit(At(408 + 45*i,62)) != (tool == Tool.Select ? -1 : 30+i))
                    throw new Exception($"Parameter target {i} for {tool} at {dpi}x");
        }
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
        // Fitting to a small display must keep the last command and the second row usable.
        foreach (var area in new[] { new Rectangle(-320,0,320,480), new Rectangle(0,-80,1280,80) })
        {
            bar.Choose((int)Tool.Text);
            bar.Arrange(new Display(area,2.5f), area);
            var bounds = bar.Bounds;
            if (!area.Contains(bounds) ||
                bar.Hit(new Point(bounds.Right - 12, bounds.Top + bounds.Height / 4)) != EditBar.Done ||
                bar.Hit(new Point(bounds.Right - 12, bounds.Top + bounds.Height * 3 / 4)) != 33)
                throw new Exception($"Toolbar clipped in {area}");
        }
    }

    private static void CopySelection()
    {
        int copies = 0, pins = 0;
        Bitmap? copied = null, pinned = null;
        void Copy(Bitmap bitmap) { copied = bitmap; copies++; }
        void Pin(Bitmap bitmap) { pinned = bitmap; pins++; }
        static void Released(Bitmap image)
        {
            try { _ = image.GetPixel(0, 0); }
            catch (ArgumentException) { return; }
            throw new Exception("Export bitmap was not released");
        }

        var error = CaptureForm.CopySelection(() => throw new ArgumentException(), Copy, Pin);
        if (error?.Contains("无法生成截图") != true || copies != 0 || pins != 0)
            throw new Exception("Export failure continued");
        var image = new Bitmap(2, 2);
        error = CaptureForm.CopySelection(() => image, _ => throw new InvalidOperationException(), Pin);
        if (error?.Contains("无法复制图片") != true || pins != 0) throw new Exception("Pinned on copy failure");
        Released(image);
        error = CaptureForm.CopySelection(() => new Bitmap(2, 2), Copy, _ => throw new InvalidOperationException());
        if (error?.Contains("已复制到剪贴板，但无法创建浮窗") != true || copies != 1)
            throw new Exception("Partial result missing");
        Released(copied!);
        if (CaptureForm.CopySelection(() => new Bitmap(2, 2), Copy, null) != null || copies != 2)
            throw new Exception("Plain copy failed");
        Released(copied!);

        using (var original = new Bitmap(160, 100))
        using (var model = new CanvasModel(original))
        {
            model.Commit(new Mark(Tool.Rectangle,[new(8,8),new(108,52)],Color.Red,3,22,14));
            error = CaptureForm.CopySelection(() => model.Export(new Rectangle(3,4,143,65)), Copy, Pin);
        }
        using (pinned)
            if (error != null || copies != 3 || pins != 1 || pinned == null || pinned != copied ||
                pinned.Size != new Size(143,65) || pinned.GetPixel(40,4).ToArgb() != Color.Red.ToArgb())
                throw new Exception("Pinned crop must outlive the canvas and match the copied image");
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
