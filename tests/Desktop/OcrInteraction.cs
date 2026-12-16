using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;

namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    static partial void ExtraTests()
    {
        VerifyOcr();
        VerifySaveAndDraw();
    }

    private static void VerifyOcr()
    {
        // Match the synthetic input to the recognition tests but take the pixels
        // from real windows through the hotkey, overlay and OCR panel.
        var r = new Rectangle(Offset(Center(Screens[0]), -215, -130), new Size(430, 174));
        void Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            using var font = new Font("Microsoft YaHei UI", 26, GraphicsUnit.Pixel);
            using var format = StringFormat.GenericTypographic;
            int x = r.X - Screens[0].Left, y = r.Y - Screens[0].Top;
            g.FillRectangle(Brushes.White, x, y, r.Width, r.Height);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString("软件测试，Windows 2026", font, Brushes.Black, x+18, y+10, format);
            g.DrawString("编号 583729", font, Brushes.Black, x+18, y+66, format);
            g.DrawString("Hello World! 中文识别。", font, Brushes.Black, x+18, y+122, format);
        }
        Covers[0].Paint += Paint;
        Covers[0].Refresh();
        Pause(200);
        nint target = BeginCapture();
        Drag(target, r.Location, End(r));
        float scale = Math.Min(GetDpiForWindow(Covers[0].Handle) / 96f, (Screens[0].Width - 12) / 502f);
        int Px(int x) => (int)Math.Round(x * scale);
        int left = Math.Max(Screens[0].Left + Px(5), r.Right - Px(502));
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
            {
                Press(target, Keys.M);
                Drag(target, Offset(r.Location, 11, 57), Offset(r.Location, 261, 108));
            }
            Click(target, new Point(left + Px(362), r.Bottom + Px(9) + Px(23)));
            nint text = 0;
            Wait(() => (text = OcrControl(target, "", true)) != 0, "OCR did not return text.", 15000);
            Pause(350);
            Console.WriteLine($"OCR panel {pass+1}: length {DrawRead(text).Length}, " +
                $"expected prefix={DrawRead(text).StartsWith("软件测试",StringComparison.Ordinal)}");
            if (pass == 0)
            {
                Check(SendMessageTimeout(text, 0xB1, 0, 4, 2, 1500, out _) != 0, "Selection failed.");
                Pause(120);
                Check(OcrControl(target, "已选择 4 个字符，按 Ctrl+C 复制", false) != 0, "Expected four selected characters.");
                uint prior = GetClipboardSequenceNumber();
                OcrClickButton(target,"复制所选");
                Console.WriteLine($"Selection changed clipboard={prior != GetClipboardSequenceNumber()}, " +
                    $"copied status={OcrControl(target, "已复制所选文字", false) != 0}, " +
                    $"busy={OcrControl(target,"剪贴板被占用或不可用，文字已保留，请稍后重试。",false) != 0}");
                Wait(() => Clipboard.GetText() == "软件测试", "Selected text not copied.");
            }
            uint seq = GetClipboardSequenceNumber();
            OcrClickButton(target,"复制全部");
            Wait(() => GetClipboardSequenceNumber() != seq && Clipboard.ContainsText(), "Copy all failed.");
            string all = Clipboard.GetText().ReplaceLineEndings("\n");
            Check(all.Contains("软件测试") && all.Contains("Windows 2026") &&
                all.Contains("Hello World") && all.Contains("中文识别") &&
                all.Contains("583729") == (pass == 0) && all.Split('\n').Length == 3 - pass,
                "Unexpected characters, line breaks or redaction.");
            Console.WriteLine(pass == 0 ? "T16 PASS partial and full copy, 3 lines, Chinese, English, digits" :
                "T17 PASS composite after mosaic, two visible lines remain; hidden digits absent");
            OcrClickButton(target, "返回编辑");
            Wait(() => OcrControl(target, "返回编辑", false) == 0, "OCR panel did not close.");
        }
        Cancel(target);
        Covers[0].Paint -= Paint;
        Covers[0].Refresh();
    }

    private static void OcrClickButton(nint hwnd, string title)
    {
        nint button = OcrControl(hwnd, title, false);
        Check(button != 0 && BelongsToApp(button) && IsWindowVisible(button), $"Missing button {title}.");
        Check(PostMessage(button,0xF5,0,0), "BM_CLICK failed");
        Pause(200);
    }

    private static nint OcrControl(nint parent, string title, bool rich)
    {
        nint match = 0;
        OcrChildren(parent, (child, _) =>
        {
            if (!BelongsToApp(child) || !IsWindowVisible(child)) return true;
            var name = new StringBuilder(256);
            if (rich)
            {
                OcrClass(child, name, name.Capacity);
                if (!name.ToString().Contains("RICHEDIT", StringComparison.OrdinalIgnoreCase)) return true;
            }
            else
            {
                GetWindowText(child, name, name.Capacity);
                if (name.ToString() != title) return true;
            }
            match = child;
            return false;
        },0);
        return match;
    }

    [DllImport("user32.dll", EntryPoint="EnumChildWindows")]
    private static extern bool OcrChildren(nint parent, Visit visit, nint param);
    [DllImport("user32.dll", EntryPoint="GetClassNameW", CharSet=CharSet.Unicode)]
    private static extern int OcrClass(nint wnd, StringBuilder name, int capacity);
}
