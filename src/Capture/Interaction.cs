namespace WorKit;

internal sealed partial class CaptureForm
{
    private TextBox? editor;
    private Font? editorFont;
    private Mark? editing, draft;
    private OcrPanel? ocrPanel;
    private CancellationTokenSource? recognition;
    private static readonly SemaphoreSlim EngineSlot = new(1);

    private void StartText(Point p)
    {
        editing = canvas.TextAt(p);
        draft = editing ?? bar.Create([p]);
        editorFont = new Font("Microsoft YaHei UI", draft.FontSize, GraphicsUnit.Pixel);
        var display = Desktop.Nearest(displays, p);
        var box = editor = new TextBox
        {
            Font = editorFont, Multiline = true, WordWrap = false, AcceptsReturn = true,
            ShortcutsEnabled = true, BorderStyle = BorderStyle.FixedSingle, ImeMode = ImeMode.On,
            BackColor = draft.Color.GetBrightness() > 0.62 ? Color.FromArgb(30,40,52) : Color.White,
            ForeColor = draft.Color, Text = draft.Text, MaxLength = 4096, Cursor = Cursors.IBeam
        };
        void Fit()
        {
            Size glyphs = CanvasModel.MeasureText(draft with { Text = box.Text + "M" });
            var size = new Size(Math.Max(glyphs.Width + 18, (int)(150 * display.Scale)), glyphs.Height + 14);
            Point origin = TextPosition(draft with { Text = box.Text });
            int space = display.Area.Right - origin.X;
            if (space >= glyphs.Width) size.Width = Math.Min(size.Width, space);
            box.Bounds = Geometry.Move(new Rectangle(origin, size), Point.Empty, display.Area);
        }
        box.TextChanged += (_, _) => Fit();
        box.KeyDown += (_, e) =>
        {
            if (e.KeyData != Keys.Enter && e.KeyData != (Keys.Control | Keys.Enter)) return;
            e.SuppressKeyPress = true;
            CommitText();
            Focus();
        };
        Controls.Add(box);
        Fit();
        box.Focus();
        box.SelectAll();
    }

    private Point TextPosition(Mark text)
    {
        var position = text.Points[0];
        if (editing != null || text.Text.Length == 0) return position;
        Size glyphs = CanvasModel.MeasureText(text);
        return Geometry.Move(new Rectangle(position, glyphs), Point.Empty, selection).Location;
    }

    private void CommitText()
    {
        if (editor == null) return;
        Mark next = draft! with { Text = editor.Text };
        if (editing == null) canvas.Commit(next with { Points = [TextPosition(next)] });
        else canvas.Replace(editing, next);
        editor.Dispose();
        editor = null;
        editorFont?.Dispose();
        editorFont = null;
        draft = editing = null;
        Invalidate();
    }

    private async void Recognize()
    {
        if (ocrPanel != null) return;
        using var source = recognition = new CancellationTokenSource();
        var token = source.Token;
        var panel = ocrPanel = new OcrPanel(current.Scale, ReturnToEditor);
        panel.Bounds = Desktop.Place(current.Area, panel.Size, selection, (int)(12 * current.Scale));
        Controls.Add(panel);
        panel.BringToFront();
        Cursor = Cursors.Default;
        Invalidate();
        try
        {
            using var image = canvas.Export(selection);
            await EngineSlot.WaitAsync(token);
            string text;
            try { text = await Task.Run(() => OcrEngine.Read(image, token), token); }
            finally { EngineSlot.Release(); }
            if (!token.IsCancellationRequested) panel.ShowResult(text);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) panel.ShowResult(null);
        }
        finally { if (recognition == source) recognition = null; }
    }

    private void ReturnToEditor()
    {
        recognition?.Cancel();
        ocrPanel?.Dispose();
        ocrPanel = null;
        Focus();
        Invalidate();
    }

    private void Finish(bool save)
    {
        try
        {
            using var image = canvas.Export(selection);
            if (save)
            {
                using var dialog = new SaveFileDialog
                {
                    Title = "保存截图", Filter = "PNG 图片|*.png", DefaultExt = "png",
                    FileName = $"WorKit-{DateTime.Now:yyyyMMdd-HHmmss}.png",
                    OverwritePrompt = true, RestoreDirectory = true, AddToRecent = false
                };
                if (dialog.ShowDialog(this) != DialogResult.OK || IsDisposed) return;
                Outputs.SavePng(image, dialog.FileName);
            }
            else Outputs.Copy(image);
            Close();
        }
        catch (Exception)
        {
            if (!IsDisposed) MessageBox.Show(this, save
                ? "无法保存 PNG。请检查文件名、磁盘空间和写入权限后重试。"
                : "无法复制图片。请检查剪贴板是否被占用后重试，或另存为 PNG。",
                "WorKit · 截图已保留", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
