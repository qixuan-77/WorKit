namespace WorKit.DesktopTests;

internal static partial class DesktopProbe
{
    private const string PanelTitle = "WorKit · 剪贴板历史";
    private static string Store => Path.Combine(Profile, "WorKit", "WorKit.data");
    private static int Payloads() => Directory.GetFiles(Store, "*.clip").Length;
    private static byte[] IndexHash() =>
        System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(Store, "index.dpapi")));

    private static void VerifyRecording(byte[] before, string operation)
    {
        Wait(() => !IndexHash().SequenceEqual(before), "No history update on " + operation);
        Pause(120);
        Console.WriteLine($"Recording PASS {operation}.");
    }

    // An editor in a separate process from WorKit. Let the Windows edit control
    // paste text natively. For pictures use the editor's own inline image model.
    private sealed class DemoEditor : TextBox
    {
        public int Requests;
        public readonly List<(int Position, Bitmap Picture)> Images = [];
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.V))
            {
                Requests++;
                if (Clipboard.ContainsImage())
                {
                    Images.Add((SelectionStart, ClipboardBitmap()));
                    SelectedText = "\uFFFC";
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var item in Images) item.Picture.Dispose();
            base.Dispose(disposing);
        }
    }

    private static nint OpenHistory()
    {
        Press(Covers[0].Handle, Keys.Alt | Keys.F2);
        nint panel = 0;
        Wait(() => IsWindowVisible(panel = Find(PanelTitle)) && GetForegroundWindow() == panel, "Panel not activated.");
        var area = Screen.FromHandle(Covers[0].Handle).WorkingArea;
        var bounds = Bounds(panel);
        Check(area.Contains(bounds) && bounds.Right == area.Right && bounds.Height == area.Height,
            $"Panel outside the original monitor work area. Panel {bounds}, work area {area}");
        return panel;
    }

    private static void SelectHistory(nint panel, int index, int? bind = null, bool hover = false)
    {
        nint list = OcrControl(panel, "历史记录列表", false);
        Check(list != 0 && GetForegroundWindow() == panel && BelongsToApp(list), "History list not available.");
        var bounds = Bounds(list);
        int Px(int units) => (int)Math.Round(units * GetDpiForWindow(panel) / 96d);
        var at = new Point(bind.HasValue ? bounds.Right - Px(77) : bounds.Left + Px(80),
            bounds.Top + index * Px(88) + Px(62));
        Check(bounds.Contains(at), "History item outside visible test rows.");
        if (hover) { Mouse(list, 0x200, at); Pause(140); return; }
        if (bind == null) { Click(list, at); return; }

        // Opening the dialog spins a modal loop. Post button-up asynchronously.
        Mouse(list, 0x200, at);
        Mouse(list, 0x201, at, 1);
        Check(ScreenToClient(list, ref at) && BelongsToApp(list) &&
            PostMessage(list, 0x202, 0, (at.X & 0xffff) | (at.Y << 16)), "Bind click failed.");
        const string title = "WorKit · 绑定快捷键";
        Wait(() => IsWindowVisible(Find(title)), "Binding dialog missing.");
        var dialog = Find(title);
        var digit = OcrControl(dialog, $"Alt+{bind.Value}", false);
        Check(digit != 0 && BelongsToApp(digit), "Missing binding button.");
        Wait(() => GetForegroundWindow() == dialog && WindowFromPoint(Center(Bounds(digit))) == digit,
            "Binding window is obscured or not active.");
        Click(digit, Center(Bounds(digit)));
        Wait(() => Find(title) == 0 && GetForegroundWindow() == panel, "Binding failed or panel deactivated.");
    }

    private static void VerifyClipboardHistory()
    {
        const string sample = "  DEMO 复制 A9\r\n\treturn 1;  ";
        var cover = Covers[0];
        // Use a native edit control as the text source. For images and privacy
        // formats keep the producer alive to service OLE delayed rendering.
        using var source = new TextBox { Multiline = true };
        _ = source.Handle;
        void CopyText(string value)
        {
            source.Text = value;
            source.SelectAll();
            uint start = GetClipboardSequenceNumber();
            Wait(() =>
            {
                source.Copy();
                return GetClipboardSequenceNumber() != start;
            }, "Demo text editor could not copy.");
        }
        using var editor = new DemoEditor { Multiline = true, AcceptsTab = true, Bounds = new Rectangle(45, 45, 400, 175) };
        cover.Controls.Add(editor);
        void Reset()
        {
            Foreground(cover.Handle);
            editor.Focus();
            editor.Text = "[]";
            editor.Select(1, 0);
            editor.Requests = 0;
            Check(editor.Focused, "Editor not focused.");
        }
        Reset();
        Check(Directory.Exists(Store) && Payloads() == 0, "Startup imported existing clipboard data.");
        CopyText(sample);
        Wait(() => Payloads() == 1, "Text not persisted.");
        Pause(180);
        var excluded = new DataObject();
        excluded.SetText("DEMO excluded");
        using var mark = new MemoryStream(new byte[4]);
        excluded.SetData("CanIncludeInClipboardHistory", false, mark);
        Clipboard.SetDataObject(excluded, false, 10, 35);
        Pause(450);
        Check(Payloads() == 1, "Private text collected.");
        using var picture = new Bitmap(320, 154);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.CadetBlue);
            g.FillRectangle(Brushes.OrangeRed, 7, 23, 60, 97);
        }
        var data = new DataObject();
        data.SetImage(picture);
        Clipboard.SetDataObject(data, false, 10, 35);
        Wait(() => Payloads() == 2, "External bitmap not persisted.");
        Pause(220);
        CopyText("DEMO C");
        Wait(() => Payloads() == 3, "Third item missing.");
        Pause(250);
        uint sequence = GetClipboardSequenceNumber();
        var panel = OpenHistory();
        SelectHistory(panel, 1, hover: true);
        SelectHistory(panel, 2, hover: true);
        Check(sequence == GetClipboardSequenceNumber(), "Hover modified the clipboard.");
        SelectHistory(panel, 2, bind: 1);
        SelectHistory(panel, 1, bind: 2);
        Check(editor.Requests == 0 && sequence == GetClipboardSequenceNumber(), "Management caused paste.");
        var index = IndexHash();
        SelectHistory(panel, 1);
        Wait(() => Find(PanelTitle) == 0 && editor.Images.Count == 1, "Editor did not receive history image.");
        Pause(200);
        Check(editor.Text == "[\uFFFC]" && editor.Images[0].Position == 1 && editor.Requests == 1, "Image count or position.");
        SamePixels(editor.Images[0].Picture, picture, "Inserted image");
        Press(cover.Handle, Keys.Control | Keys.V);
        Check(editor.Images.Count == 2 && editor.Images[1].Position == 2, "Repeat paste failed.");
        SamePixels(editor.Images[1].Picture, picture, "Repeated image");
        Reset();
        SelectHistory(OpenHistory(), 2);
        Wait(() => editor.Text == "[" + sample + "]", "History text or insertion position mismatch.");
        Pause(250);
        Check(editor.Requests == 1 && Clipboard.GetText() == sample && IndexHash().SequenceEqual(index),
            "History replay affected ordering or repeated.");
        Console.WriteLine("C01–03 C10 P01 P06–09 P11 S01–02 PASS external text/image, privacy, hover, binding, original position, pixels and repeat.");
        Stop();
        Check(AltAvailable(Keys.F2) && AltAvailable(Keys.D1) && AltAvailable(Keys.D2),
            "Clipboard hotkeys not released or occupied by another application.");
        Start();
        Wait(() => !AltAvailable(Keys.F2) && !AltAvailable(Keys.D1) && !AltAvailable(Keys.D2),
            "Clipboard shortcuts not restored.");
        Check(Find(Settings) == 0, "Conflict at restart, refusing input.");
        Reset();
        Press(cover.Handle, Keys.Alt | Keys.D1);
        Wait(() => editor.Text == "[" + sample + "]", "Alt+1 text failed.");
        Check(editor.Requests == 1, "Alt+1 triggered multiple times.");
        Press(cover.Handle, Keys.Control | Keys.V);
        Check(editor.Text == "[" + sample + sample + "]", "Ctrl+V after Alt+1 failed.");
        Reset();
        Press(cover.Handle, Keys.Alt | Keys.D2);
        Wait(() => editor.Images.Count == 3, "Alt+2 image failed.");
        Check(editor.Images[2].Position == 1 && editor.Requests == 1 && editor.Text == "[\uFFFC]", "Alt+2 count or position.");
        SamePixels(editor.Images[2].Picture, picture, "Fixed image");
        Check(Payloads() == 3 && IndexHash().SequenceEqual(index), "Fixed paste modified history.");
        Console.WriteLine("C11 S04 S05 S13 S14 PASS restart, Alt+1 text, Alt+2 image, position, count, pixels, repeat, no feedback.");
        Reset();
        var previous = GetClipboardSequenceNumber();
        Wait(() => OpenClipboard(cover.Handle), "Cannot hold clipboard.");
        try { Press(cover.Handle, Keys.Alt | Keys.D1); Pause(750); }
        finally { Check(CloseClipboard(), "Clipboard unlock failed."); }
        Check(previous == GetClipboardSequenceNumber() && editor.Requests == 0 && editor.Text == "[]", "Stale paste.");
        panel = OpenHistory();
        OcrClickButton(panel, "暂停记录");
        CopyText("DEMO paused");
        Pause(250);
        OcrClickButton(panel, "恢复记录");
        Pause(300);
        Check(Payloads() == 3, "Pause or resume collected old content.");
        CopyText("DEMO resumed");
        Wait(() => Payloads() == 4, "No collection after resume.");
        Press(panel, Keys.Escape);
        Wait(() => Find(PanelTitle) == 0, "Esc did not close panel.");
        Check(editor.Requests == 0, "Cancel triggered paste.");
        Console.WriteLine("P15 C15 C16 PASS locked clipboard, pause and resume.");
        Console.WriteLine("History before cycles: " + Resources());
        uint before = GetGuiResources(App.Handle, 0);
        for (int i = 0; i < 12; i++)
        {
            Reset();
            panel = OpenHistory();
            Press(panel, i % 2 == 0 ? Keys.Alt | Keys.F2 : Keys.Escape);
            Wait(() => Find(PanelTitle) == 0, "Toggle failed.");
            Check(editor.Requests == 0, "Toggle triggered paste.");
        }
        Check(GetGuiResources(App.Handle, 0) < before + 40, "GDI resources grew during panel cycles.");
        Console.WriteLine("P10 PASS 12 panel cycles, Escape/toggle. " + Resources());
        Reset();
        panel = OpenHistory();
        using var alternate = new DemoEditor { Text = "DEMO", Bounds = new Rectangle(50, 300, 390, 80) };
        cover.Controls.Add(alternate);
        editor.Enabled = false;
        cover.ActiveControl = alternate;
        uint last = GetClipboardSequenceNumber();
        SelectHistory(panel, 3);
        Wait(() => Find(PanelTitle) == 0 && GetClipboardSequenceNumber() != last, "No manual fallback.");
        Pause(1100);
        Check(Clipboard.GetText() == sample && editor.Requests == 0 && alternate.Requests == 0 &&
            alternate.Text == "DEMO" && editor.Text == "[]", "Pasted to an invalid or alternate edit control.");
        Console.WriteLine("P13 PASS disabled original input, alternate editor untouched, manual copy preserved.");
        cover.Controls.Remove(alternate);
        cover.Controls.Remove(editor);
        cover.Refresh();
    }
}
