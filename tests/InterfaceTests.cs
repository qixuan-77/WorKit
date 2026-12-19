using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WorKit;

internal static class InterfaceTests
{
    public static void Run()
    {
        // Render real controls off screen, using only generated DEMO data.
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"demo-{Guid.NewGuid():N}")).FullName;
        var fake = new ShellTests.FakeHotkeys();
        using var controller = new ClipboardController(root, root, new HotkeyRegistration(fake),
            _ => throw new InvalidOperationException("DEMO storage warning"));
        var store = controller.Store;
        if (controller.Warning != null || fake.Held.Count != 2) throw new Exception("Initial registration failed");
        var image = Chart();
        var text = ClipContent.FromText("本周工作安排\r\n\t周一  核对版本清单\r\n\t周三  复查界面布局\r\n\t周五  汇总测试结果");
        Change(controller.BindAsync(1, text));
        Change(controller.BindAsync(2, image));
        if (fake.Held.Count != 4) throw new Exception("Binding was not registered");
        store.Add(ClipContent.FromText("if (items.Count > 0)\r\n{\r\n    Render(items);\r\n}"));
        store.Add(ClipContent.FromText("会议纪要已整理，请查收附件。"));
        store.Add(ClipContent.FromText(@"D:\Projects\WorKit\artifacts"));
        store.Add(text);
        store.Add(image);
        using var view = new ClipboardController(Path.Combine(root, "fresh"), root, new HotkeyRegistration(new ShellTests.FakeHotkeys()),
            _ => throw new InvalidOperationException());
        using (var empty = new HistoryPanel(view, _ => throw new Exception(), () => throw new Exception()))
        {
            _ = empty.Handle;
            empty.Arrange(new Rectangle(0, 0, 1280, 700), 1);
            Render(empty, root, "empty");
        }
        using (var history = new HistoryPanel(controller, _ => throw new Exception(), () => throw new Exception()))
        {
            _ = history.Handle;
            history.Arrange(new Rectangle(0, 0, 1800, 720), 1);
            WaitForPreview(history);
            Render(history, root, "history");
            store.Add(text);
            Application.DoEvents();
        }
        using (var textPanel = new HistoryPanel(controller, _ => throw new Exception(), () => throw new Exception()))
        {
            _ = textPanel.Handle;
            textPanel.Arrange(new Rectangle(0, 0, 1800, 720), 1);
            WaitForPreview(textPanel);
            Render(textPanel, root, "text");
        }
        using (var settings = new ShortcutForm(controller))
        {
            _ = settings.Handle;
            string[] pages = ["hotkeys", "preferences", "slots"];
            for (int i = 0; i < pages.Length; i++)
            {
                settings.SelectPage(i);
                Render(settings, root, pages[i]);
            }
        }
        Change(controller.ClearAsync());
        if (store.Entries.Count != 0 || store.Read(store.Slot(1)!).Text != text.Text) throw new Exception("Slot lost");
        Change(controller.BindAsync(1, null));
        if (fake.Held.Count != 3 || store.Slot(1) != null) throw new Exception("Unbind failed");
        Change(controller.SaveAsync(controller.Settings with { History = new Hotkey(Keys.Control | Keys.F7),
            Position = PanelPosition.Bottom, Recording = false }));
        var settingsFile = new SettingsFile(root, root);
        if (controller.Settings != settingsFile.Read(out _) || controller.Settings.Recording) throw new Exception("Settings mismatch");
        StressHistory(controller);
        Console.WriteLine($"DEMO interface renders: {root}");
    }

    private static void StressHistory(ClipboardController controller)
    {
        var store = controller.Store;
        for (int i = 0; i < 200; i++)
            store.Add(ClipContent.FromText($"DEMO {i}  多行文字\r\n\t" + new string('x', 320)));
        var events = new List<HistoryList.Area>();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using var pixels = new Bitmap(400, 440);
        using (var list = new HistoryList { Size = pixels.Size })
        {
            list.SetScale(1);
            list.RefreshEntries(store);
            list.Chosen += (_, area) => events.Add(area);
            // Drive the actual protected handlers of our off-screen control.
            // No OS keystrokes, foreground changes or system clipboard access.
            void Pointer(string method, int x, int y, int delta = 0)
            {
                var handler = typeof(HistoryList).GetMethod(method,
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?? throw new MissingMethodException(method);
                handler.Invoke(list, [new MouseEventArgs(MouseButtons.Left, 1, x, y, delta)]);
            }
            for (int i = 0; i < 196; i++)
            {
                Pointer("OnMouseMove", 80, 4 * 88 + 22);
                list.DrawToBitmap(pixels, list.ClientRectangle);
                if (list.SelectedId != store.Entries[i + 4].Id) throw new Exception("Scroll selection mismatch");
                Pointer("OnMouseWheel", 80, 4 * 88 + 22, -120);
            }
            if (events.Count != 0) throw new Exception("Hover invoked an action");
            foreach (int x in new[] { 306, 352, 329, 80 })
            {
                Pointer("OnMouseDown", x, 62);
                Pointer("OnMouseUp", x, 62);
            }
            Pointer("OnMouseDown", 80, 62);
            list.RefreshEntries(store);
            Pointer("OnMouseUp", 80, 62);
            if (!events.SequenceEqual([HistoryList.Area.Bind, HistoryList.Area.Remove, HistoryList.Area.Body]))
                throw new Exception("Row management and paste targets overlap");
        }
        Console.WriteLine($"DEMO 200 rows, 196 scroll/render steps in {timer.ElapsedMilliseconds} ms.");
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        uint Gdi() => GetGuiResources(process.Handle, 0);
        uint before = Gdi();
        for (int i = 0; i < 150; i++)
        {
            if (i % 30 == 0 && Gdi() > before + 20) throw new Exception("Panel GDI resource growth");
            using var panel = new HistoryPanel(controller, _ => throw new Exception(), () => throw new Exception());
            // Match ShowAt: arrange fonts and geometry before creating the HWND.
            panel.Arrange(new Rectangle(-1280, -800, 1280, 752), 1.25f);
            _ = panel.Handle;
            using var bitmap = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(bitmap, panel.ClientRectangle);
            if (panel.Controls.OfType<HistoryList>().Single().SelectedId != store.Entries[0].Id)
                throw new Exception("Latest item not selected");
            Application.DoEvents();
        }
        Application.DoEvents();
        uint after = Gdi();
        Console.WriteLine($"DEMO 150 off-screen panel lifetimes, GDI objects {before} -> {after}.");
        if (before == 0 || after == 0 || after > before + 20) throw new Exception("Panel GDI resource growth");
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern uint GetGuiResources(nint process, uint flags);

    private static void Change(Task<string?> operation)
    {
        long until = Environment.TickCount64 + 6000;
        while (!operation.IsCompleted && Environment.TickCount64 < until)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        if (!operation.IsCompleted || operation.GetAwaiter().GetResult() != null)
            throw new Exception("DEMO controller update failed");
    }

    private static void WaitForPreview(HistoryPanel panel)
    {
        long until = Environment.TickCount64 + 6000;
        while (!panel.PreviewReady && Environment.TickCount64 < until)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        if (!panel.PreviewReady) throw new InvalidOperationException("Preview timed out");
    }

    private static void Render(Form form, string root, string name)
    {
        static void CreateHandles(Control control)
        {
            _ = control.Handle;
            foreach (Control child in control.Controls) CreateHandles(child);
        }
        CreateHandles(form);
        form.PerformLayout();
        Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
    }

    private static ClipContent Chart()
    {
        using var picture = new Bitmap(960, 620);
        using var graphics = Graphics.FromImage(picture);
        graphics.Clear(Color.FromArgb(228, 246, 242));
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var heading = new Font("Microsoft YaHei UI", 32, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Microsoft YaHei UI", 23, FontStyle.Regular, GraphicsUnit.Pixel);
        using var dark = new SolidBrush(Color.FromArgb(19, 55, 68));
        using var teal = new SolidBrush(Color.FromArgb(0, 128, 115));
        using var pale = new SolidBrush(Color.FromArgb(144, 210, 196));
        graphics.DrawString("每周任务完成情况", heading, dark, 58, 51);
        graphics.DrawString("DEMO    /    近 7 天", small, teal, 60, 110);
        int[] data = [14, 9, 18, 12, 20, 7, 5];
        for (int i = 0; i < 7; i++)
        {
            int x = 67 + i * 122, height = data[i] * 15;
            graphics.FillRectangle(i == 4 ? teal : pale, x, 510 - height, 84, height);
            graphics.DrawString(data[i].ToString(), small, dark, x + 20, 468 - height);
            graphics.DrawString("周" + "一二三四五六日"[i], small, dark, x + 14, 535);
        }
        using var stream = new MemoryStream();
        picture.Save(stream, ImageFormat.Png);
        return ClipContent.FromPng(stream.ToArray());
    }
}
