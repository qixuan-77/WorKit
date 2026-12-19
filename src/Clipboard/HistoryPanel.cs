using System.Drawing.Drawing2D;

namespace WorKit;

internal sealed class HistoryPanel : Form
{
    private static readonly SemaphoreSlim PreviewWork = new(1);
    private readonly ClipboardController _controller;
    private readonly Action<HistoryEntry> _paste;
    private readonly HistoryList _list = new();
    private readonly ActionButton _settings = new("设置") { Glyph = Symbol.Settings };
    private readonly ActionButton _close = new("") { AccessibleName = "关闭", Glyph = Symbol.Close, Danger = true };
    private readonly ActionButton _toggle = new("");
    private readonly ActionButton _clear = new("清空历史") { Danger = true };
    private readonly PictureBox _picture = new()
    {
        SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Surface, Visible = false, AccessibleName = "完整图片"
    };
    private readonly TextBox _text = new()
    {
        Multiline = true, ReadOnly = true, BackColor = Color.White, ForeColor = Theme.Ink,
        BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Both, WordWrap = false,
        Visible = false, AccessibleName = "完整原文", MaxLength = 0, TabStop = false
    };
    private Font? _body, _title, _bold, _small, _reading;
    private float _scale;
    private HistoryEntry? _entry;
    private string _message = "";
    private string? _error;
    private CancellationTokenSource? _loading;
    private bool _dialog;
    internal bool PreviewReady { get; private set; }
    private int Px(int units) => (int)Math.Round(units * _scale);

    public HistoryPanel(ClipboardController controller, Action<HistoryEntry> paste, Action settings)
    {
        _controller = controller;
        _paste = paste;
        Text = "WorKit · 剪贴板历史";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.White;
        ForeColor = Theme.Ink;
        Controls.AddRange([_list, _settings, _close, _text, _picture, _toggle, _clear]);
        _close.Click += (_, _) => Close();
        _settings.Click += (_, _) => settings();
        _toggle.Click += (_, _) => controller.ToggleRecording();
        _clear.Click += async (_, _) =>
        {
            _dialog = true;
            bool clear = SettingsConfirm.Clear(this);
            _dialog = false;
            if (clear) ShowError(await controller.ClearAsync());
        };
        _list.Preview += Preview;
        _list.Chosen += Choose;
        controller.Store.Changed += HistoryChanged;
        controller.Updated += UpdateState;
    }

    internal static Rectangle Placement(Rectangle work, float scale, PanelPosition position)
    {
        int Fit(int units, int limit) => Math.Min(limit, Math.Max(1, (int)Math.Round(units * scale)));
        int width = position switch
        {
            PanelPosition.Top or PanelPosition.Bottom => work.Width,
            PanelPosition.Center => Fit(1000, work.Width),
            _ => Math.Max(Fit(914, work.Width), Math.Min(Fit(1170, work.Width), work.Width * 55 / 100))
        };
        int height = position switch
        {
            PanelPosition.Left or PanelPosition.Right => work.Height,
            PanelPosition.Center => Fit(724, work.Height),
            _ => Math.Max(Fit(522, work.Height), work.Height * 56 / 100)
        };
        int x = position == PanelPosition.Right ? work.Right - width : work.Left + (position == PanelPosition.Center ? (work.Width - width) / 2 : 0);
        int y = position == PanelPosition.Bottom ? work.Bottom - height : work.Top + (position == PanelPosition.Center ? (work.Height - height) / 2 : 0);
        return new Rectangle(x, y, width, height);
    }

    public void ShowAt(Rectangle workArea)
    {
        var screen = Desktop.Nearest(Desktop.Displays(Rectangle.Empty), workArea.Location);
        Arrange(workArea, screen.Scale);
        Show();
        Activate();
        _list.Focus();
    }

    internal void Arrange(Rectangle workArea, float scale)
    {
        Bounds = Placement(workArea, scale, _controller.Settings.Position);
        _scale = Math.Min(scale, Math.Min(Width / 680f, Height / 328f));
        Font Face(int units, FontStyle style = FontStyle.Regular) =>
            new("Microsoft YaHei UI", Math.Max(1, Px(units)), style, GraphicsUnit.Pixel);
        DisposeFonts();
        Font = _body = Face(14);
        _title = Face(20, FontStyle.Bold);
        _bold = Face(15, FontStyle.Bold);
        _small = Face(13);
        _text.Font = _reading = Face(16);
        int split = Math.Clamp((int)(Width * .4), Px(355), Px(465));
        _list.SetScale(_scale);
        _list.Bounds = Rectangle.FromLTRB(1, Px(114), split, Height - Px(62));
        _settings.Bounds = new Rectangle(Width - Px(150), Px(16), Px(88), Px(34));
        _close.Bounds = new Rectangle(Width - Px(52), Px(16), Px(34), Px(34));
        _toggle.Bounds = new Rectangle(Width - Px(238), Height - Px(48), Px(112), Px(34));
        _clear.Bounds = new Rectangle(Width - Px(116), Height - Px(48), Px(98), Px(34));
        _picture.Bounds = _text.Bounds = Rectangle.FromLTRB(split + Px(22), Px(134), Width - Px(22), Height - Px(114));
        _entry = null;
        UpdateState();
    }

    private void HistoryChanged()
    {
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(UpdateState); }
        catch (InvalidOperationException) { /* Closed while a recording was being saved. */ }
    }

    private void UpdateState()
    {
        if (IsDisposed || _scale <= 0) return;
        _list.RefreshEntries(_controller.Store);
        bool recording = _controller.Settings.Recording;
        _toggle.Text = recording ? "暂停记录" : "恢复记录";
        _toggle.Glyph = recording ? Symbol.Pause : Symbol.Play;
        _clear.Enabled = _controller.Store.Entries.Count != 0;
        var next = _controller.Store.Entries.FirstOrDefault(e => e.Id == _list.SelectedId);
        if (next?.Id != _entry?.Id || next == null) Preview(next);
        else _entry = next;
        Invalidate();
    }

    private async void Choose(HistoryEntry entry, HistoryList.Area area)
    {
        _error = null;
        if (area == HistoryList.Area.Body)
        {
            _paste(entry);
            return;
        }
        if (area == HistoryList.Area.Remove)
        {
            ShowError(await _controller.RemoveAsync(entry.Id));
            return;
        }
        // Modal activation alone can leave a normal window behind its disabled,
        // topmost owner. Match the owner's z-order band before creating the HWND.
        using var dialog = new SettingsBinding(_controller, entry) { TopMost = this.TopMost };
        _dialog = true;
        try { dialog.ShowDialog(this); }
        finally
        {
            _dialog = false;
            if (!IsDisposed && Visible) _list.Focus();
        }
    }

    private void ShowError(string? error)
    {
        if (IsDisposed) return;
        _error = error;
        Invalidate();
    }

    private void ReleasePreview()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        var old = _picture.Image;
        _picture.Image = null;
        old?.Dispose();
    }

    private async void Preview(HistoryEntry? entry)
    {
        ReleasePreview();
        _entry = entry;
        _picture.Visible = _text.Visible = false;
        _text.Clear();
        _message = entry != null ? "正在加载预览…" : _controller.Settings.Recording ?
            "复制文字或图片后，在这里查看完整内容。" : "记录已暂停，恢复后会收录新复制的内容。";
        PreviewReady = entry == null;
        Invalidate();
        if (entry == null) return;
        _loading = new CancellationTokenSource();
        var token = _loading.Token;
        Bitmap? image = null;
        try
        {
            // Coalesce rapid pointer movement. Never decode two full images concurrently.
            await Task.Delay(45, token);
            await PreviewWork.WaitAsync(token);
            string? text;
            try
            {
                text = await Task.Run(() =>
                {
                    var content = _controller.Store.Read(entry);
                    if (content.Png != null && !token.IsCancellationRequested) image = content.DecodeImage();
                    return content.Text;
                }, token);
            }
            finally { PreviewWork.Release(); }
            if (token.IsCancellationRequested) return;
            _message = "";
            if (text != null)
            {
                _text.Text = text.ReplaceLineEndings();
                _text.Select(0, 0);
                _text.Visible = true;
            }
            else
            {
                _picture.Image = image;
                image = null;
                _picture.Visible = true;
            }
            PreviewReady = true;
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) _message = "无法打开此记录，请检查本地存储或重新复制。";
        }
        finally
        {
            image?.Dispose();
            if (!token.IsCancellationRequested) Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_body == null || _title == null || _small == null || _bold == null) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int split = _list.Right;
        using var hair = new Pen(Theme.Line);
        void Label(string value, Font font, Color color, int left, int top, int right, int h, bool alignRight = false)
        {
            var area = new Rectangle(left, top, Math.Max(1, right - left), h);
            TextRenderer.DrawText(g, value, font, area, color, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | (alignRight ? TextFormatFlags.Right : TextFormatFlags.Left));
        }
        g.DrawRectangle(hair, 0, 0, Width - 1, Height - 1);
        foreach (int y in new[] { Px(66), Px(113), Height - Px(62) }) g.DrawLine(hair, 0, y, Width, y);
        g.DrawLine(hair, split, Px(66), split, Height - Px(62));
        Theme.Round(g, new Rectangle(Px(18), Px(15), Px(36), Px(36)), Px(8), Theme.Accent);
        Theme.Icon(g, Symbol.Clipboard, new Point(Px(36), Px(33)), _scale, Color.White);
        Label("剪贴板历史", _title, Theme.Ink, Px(62), 0, Px(183), Px(66));
        Label(_controller.Settings.History.ToString(), _body, Theme.Accent, Px(184), 0, Width - Px(155), Px(66));
        Label("最近复制", _bold, Theme.Ink, Px(16), Px(66), Px(126), Px(47));
        Label("悬停预览，单击粘贴", _small, Theme.Muted, Px(135), Px(66), split - Px(12), Px(47), true);
        Label(_entry == null ? "内容预览" : _entry.IsImage ? "图片预览" : "文字预览",
            _bold, Theme.Ink, split + Px(18), Px(66), split + Px(115), Px(47));
        if (_entry is { } entry)
        {
            string size = entry.IsImage ? $"{Theme.Summary(entry)}    ·    " : "";
            Label(size + Theme.SizeOf(entry.Bytes), _small, Theme.Muted, split + Px(116), Px(66), Width - Px(19), Px(47), true);
            Label($"复制于 {entry.CopiedAt.LocalDateTime:yyyy/MM/dd  HH:mm:ss}", _small, Theme.Muted,
                split + Px(18), _picture.Bottom, Width - Px(16), Px(52));
        }
        if (_message.Length != 0)
            TextRenderer.DrawText(g, _message, _body, _picture.Bounds,
                Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        var settings = _controller.Settings;
        string state = settings.Recording ? "记录中" : "已暂停";
        var store = _controller.Store;
        string summary = $"{state}     {store.Entries.Count} / {settings.MaxCount} 条     {Theme.SizeOf(store.TotalBytes)} / {settings.MaxMiB} MiB";
        string? error = _error ?? store.Warning;
        Label(error ?? summary, _body, error == null ? Theme.Muted : Theme.Warning,
            Px(16), Height - Px(62), _toggle.Left - Px(10), Px(62));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (Visible && !_dialog && !Disposing && !IsDisposed)
            BeginInvoke(() => { if (!IsDisposed && Visible && !_dialog && !ContainsFocus) Close(); });
    }

    private void DisposeFonts()
    {
        _body?.Dispose();
        _title?.Dispose();
        _bold?.Dispose();
        _small?.Dispose();
        _reading?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller.Store.Changed -= HistoryChanged;
            _controller.Updated -= UpdateState;
            ReleasePreview();
        }
        base.Dispose(disposing);
        if (disposing) DisposeFonts();
    }
}
