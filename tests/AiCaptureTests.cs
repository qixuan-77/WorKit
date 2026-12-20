using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WorKit;

// Real off-screen WinForms controls. Only DEMO bitmaps and in-memory clipboard,
// model and pin callbacks are used. No desktop capture, input or system copy.
internal static class AiCaptureTests
{
    public static void Run()
    {
        string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,
            $"ai-capture-DEMO-{Guid.NewGuid():N}")).FullName;
        Toolbar(root);
        NativeEntry();
        foreach (var area in new Rectangle[] { new(-1920, 0, 1920, 1020), new(0, -1440, 2560, 1440), new(0,0,640,480) })
        foreach (var size in new Size[] { new(3200,820), new(430,4800), new(800,800), new(16000,2) })
        {
            var position = PinGeometry.Generated(size, new Rectangle(area.Left - 400, area.Top - 200, 680, 310), area);
            var image = PinGeometry.ImageBounds(position.Size, size);
            if (!area.Contains(PinGeometry.Initial(position)) ||
                Math.Abs(image.Width * (double)size.Height - image.Height * (double)size.Width) >
                    Math.Max(size.Width, size.Height))
                throw new Exception("Generated pin extends beyond screen or distorts the chart");
        }
        foreach (bool pin in new[] { true, false })
        foreach (string state in new[] { "ok", "changed", "busy", "cancel", "error", "shutdown" })
            Exercise(root, pin, state);
        Exercise(root, true, "pin-error");
        Console.WriteLine($"DEMO AI capture controls and simulated delivery: {root}");
    }

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hwnd, uint message, nint wParam, string? value);

    private static void NativeEntry()
    {
        int attempts = 0;
        var result = new TaskCompletionSource<Bitmap>();
        using var form = new AiPrompt(ImageOf(Color.Salmon), new(0, 0, 310, 160), (_, prompt, token, _) =>
        {
            if (prompt == "弄成柱状图") attempts++;
            token.Register(() => result.TrySetCanceled(token));
            return result.Task;
        }, () => false, (_, _) => throw new Exception(), () => 1, (_, _, _, _) => throw new Exception());
        _ = form.Handle;
        foreach (Control control in form.Controls) _ = control.Handle;
        var input = form.Controls.OfType<TextBox>().Single();
        var submit = form.Controls.OfType<ActionButton>().Single(b => b.Primary);
        void Key(Keys keys) => typeof(AiPrompt).GetMethod("ProcessCmdKey",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, [new Message(), keys]);
        void CheckEntry(string name, string text)
        {
            Console.WriteLine($"DEMO {name} length={input.Text.Length} enabled={submit.Enabled}");
            if (input.Text != text || submit.Enabled != !string.IsNullOrWhiteSpace(text))
                throw new Exception($"Stale submit button after {name}");
        }
        // Only target the edit handle owned by this hidden test form.
        SendMessage(input.Handle, 0x102, '图', null);
        CheckEntry("WM_CHAR", "图");
        input.SelectAll();
        SendMessage(input.Handle, 0xC2, 1, "");
        CheckEntry("EM_REPLACESEL clear", "");
        SendMessage(input.Handle, 0x0C, 0, "弄成柱状图");
        CheckEntry("WM_SETTEXT", "弄成柱状图");
        SendMessage(input.Handle, 0x0C, 0, " ");
        CheckEntry("WM_SETTEXT blank", " ");
        input.SelectAll();
        SendMessage(input.Handle, 0xC2, 1, "弄成柱状图");
        CheckEntry("EM_REPLACESEL", "弄成柱状图");
        Key(Keys.Control | Keys.Enter);
        if (attempts != 1 || submit.Enabled || !input.ReadOnly) throw new Exception("Ctrl+Enter failed");
        Key(Keys.Escape);
        Application.DoEvents();
        if (!result.Task.IsCanceled || !submit.Enabled || input.ReadOnly) throw new Exception("Esc failed");
        Key(Keys.Escape);
        if (!form.IsDisposed) throw new Exception("Prompt remained open after Escape");
    }

    // The real PinForm paints into a bitmap. Do not show any topmost window or
    // move the cursor. Both the source chart and its preview remain independent.
    internal static void RenderPin(Bitmap image, string path)
    {
        using var form = new PinForm();
        var work = Screen.PrimaryScreen!.WorkingArea;
        var bounds = PinGeometry.Generated(image.Size, work, work);
        form.PreparePicture((Bitmap)image.Clone(), bounds);
        _ = form.Handle;
        var close = PinGeometry.CloseButton(form.ClientSize, form.DeviceDpi);
        var mouse = new MouseEventArgs(MouseButtons.None, 0, close.Left + close.Width / 2, close.Top + close.Height / 2, 0);
        typeof(PinForm).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [mouse]);
        using var pixels = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(pixels, form.ClientRectangle);
        if (!form.TopMost || !work.Contains(form.Bounds) || !form.ClientRectangle.Contains(close) ||
            pixels.GetPixel(mouse.X, mouse.Y).ToArgb() != Color.White.ToArgb())
            throw new Exception("Pin is outside work area or missing its close button.");
        pixels.Save(path, ImageFormat.Png);
    }

    private static void Toolbar(string root)
    {
        using var surface = new Bitmap(910, 178);
        using var canvas = new CanvasModel(surface);
        using var graphics = Graphics.FromImage(surface);
        graphics.Clear(Color.FromArgb(41,56,78));
        var bar = new EditBar();
        foreach (bool available in new[] { false, true })
        {
            if (available) bar.SetAi(true, "");
            int y = available ? 90 : 0;
            bar.Arrange(new Display(new Rectangle(0, y, 910, 560), 1.5f), new Rectangle(0,y,890,2));
            bar.Track(new Point(bar.Bounds.X + 770, bar.Bounds.Y + 35));
            if (bar.Hover != EditBar.Ai || bar.AiEnabled != available ||
                bar.Hint != (available ? "AI 生图" : "请先在设置中下载 AI 模型"))
                throw new Exception("Wrong AI tool state");
            bar.Paint(graphics, canvas);
            if ((surface.GetPixel(bar.Bounds.X + 753, bar.Bounds.Y + 16).ToArgb() == Color.White.ToArgb()) == available)
                throw new Exception("Wrong disabled hover highlight");
        }
        if (!bar.SetAi(false, "模型损坏，请重新下载") || bar.AiEnabled || !bar.Hint.Contains("损坏"))
            throw new Exception("Stale model availability");
        surface.Save(Path.Combine(root, "toolbar.png"), ImageFormat.Png);
    }

    private static void Exercise(string root, bool pin, string state)
    {
        int runs = 0, writes = 0, pins = 0;
        uint stamp = 23;
        var generation = new TaskCompletionSource<Bitmap>();
        CancellationToken cancellation = default;
        var source = ImageOf(Color.Salmon);
        using var form = new AiPrompt(source, new Rectangle(100,100,310,160), (image, prompt, token, progress) =>
        {
            runs++;
            if (image != source || prompt != "弄成柱状图") throw new Exception("Wrong AI prompt");
            cancellation = token;
            progress.Report("正在加载本地模型…");
            return generation.Task;
        }, () => pin, (bitmap, bounds) =>
        {
            if (state == "pin-error") throw new InvalidOperationException();
            if (state == "ok") RenderPin(bitmap, Path.Combine(root, "pin.png"));
            if (bitmap.GetPixel(0,0).ToArgb() == Color.Teal.ToArgb()) pins++;
            bitmap.Dispose();
        }, () => stamp, (bitmap, owner, expected, token) =>
        {
            if (state == "busy") throw new InvalidOperationException();
            if (!ClipboardNative.IsCurrent(expected, stamp)) return Task.FromResult(false);
            if (bitmap.GetPixel(0,0).ToArgb() == Color.Teal.ToArgb()) writes++;
            stamp++;
            return Task.FromResult(true);
        });
        _ = form.Handle;
        foreach (Control control in form.Controls) _ = control.Handle;
        var input = form.Controls.OfType<TextBox>().Single();
        var submit = form.Controls.OfType<ActionButton>().Single(b => b.Primary);
        var cancel = form.Controls.OfType<ActionButton>().Single(b => !b.Primary);
        void Click(ActionButton button) => typeof(ActionButton).GetMethod("OnClick",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(button, [EventArgs.Empty]);
        void Render(string name)
        {
            if (!pin) return;
            using var pixels = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(pixels, new Rectangle(Point.Empty, pixels.Size));
            pixels.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
        }
        input.Text = "  ";
        Click(submit);
        if (submit.Enabled || runs != 0) throw new Exception("Blank instruction accepted");
        input.Text = " 弄成柱状图 ";
        // Simulate IME composition without sending messages to the system IME.
        var composing = input.GetType().GetProperty("Composing", BindingFlags.Instance | BindingFlags.NonPublic)!;
        composing.SetValue(input, true);
        Click(submit);
        if (runs != 0) throw new Exception("IME composition triggered submission");
        composing.SetValue(input, false);
        if (state == "ok") Render("prompt");
        Click(submit);
        Click(submit);
        Application.DoEvents();
        if (runs != 1 || !input.ReadOnly || submit.Enabled) throw new Exception("Duplicate or missing submission");
        if (state == "ok") Render("loading");
        if (state == "changed") stamp++;
        if (state == "cancel") Click(cancel);
        if (state == "shutdown") form.Dispose();
        if (state == "error") generation.SetException(new InvalidDataException("无法可靠估算，请包含完整刻度。"));
        else generation.SetResult(ImageOf(Color.Teal));
        Application.DoEvents();
        if (state is "cancel" or "error" or "shutdown")
        {
            if (pins != 0 || writes != 0 || cancellation.IsCancellationRequested != (state != "error") ||
                (state != "shutdown" && (!submit.Enabled || input.ReadOnly)))
                throw new Exception($"Unexpected result after {state}");
            if (state == "error") Render("error");
            return;
        }
        if (state == "ok")
        {
            if (writes != 1 || pins != (pin ? 1 : 0) || !form.IsDisposed) throw new Exception("Copy or pin failed");
            return;
        }
        bool failedPin = state == "pin-error";
        if (form.IsDisposed || !submit.Enabled || !input.ReadOnly || pins != (pin && !failedPin ? 1 : 0) ||
            writes != (failedPin ? 1 : 0) || submit.Text != (failedPin ? "重试浮窗" : "复制生成图片"))
            throw new Exception("Missing recovery after " + state);
        Render(state);
        state = "recovered";
        Click(submit);
        if (runs != 1 || writes != 1 || pins != (pin ? 1 : 0) || !form.IsDisposed)
            throw new Exception("Manual recovery lost or duplicated an output");
    }

    private static Bitmap ImageOf(Color color)
    {
        var bitmap = new Bitmap(310, 160);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(color);
        using var font = new Font("Segoe UI", 42, FontStyle.Bold);
        graphics.DrawString("DEMO", font, Brushes.White, 58, 43);
        return bitmap;
    }
}
