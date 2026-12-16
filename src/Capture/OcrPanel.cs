namespace WorKit;

internal sealed class OcrPanel : Panel
{
    private static readonly Color Accent = Color.FromArgb(0, 127, 113);
    private static readonly Color Muted = Color.FromArgb(78, 100, 110);
    private static readonly Color Surface = Color.FromArgb(244, 248, 249);
    private static readonly Color Warning = Color.FromArgb(175, 57, 30);
    private readonly Font _body;
    private readonly Font _heading;
    private readonly Font _small;
    private readonly Font _reading;
    private readonly RichTextBox _result;
    private readonly Label _message;
    private readonly Label _status;
    private readonly Button _selected;
    private readonly Button _all;

    public OcrPanel(float scale, Action onBack)
    {
        int Px(int logical) => (int)Math.Round(logical * scale);
        Rectangle Box(int x, int y, int w, int h) => new(Px(x), Px(y), Px(w), Px(h));
        Font Face(int size, FontStyle style = FontStyle.Regular) =>
            new("Microsoft YaHei UI", Px(size), style, GraphicsUnit.Pixel);
        const AnchorStyles horizontal = AnchorStyles.Left | AnchorStyles.Right;
        const AnchorStyles bottomRight = AnchorStyles.Bottom | AnchorStyles.Right;

        SuspendLayout();
        DoubleBuffered = true;
        ResizeRedraw = true;
        Size = new Size(Px(408), Px(316));
        BackColor = Color.White;
        ForeColor = Color.FromArgb(24, 48, 59);
        AccessibleName = "文字识别";
        Font = _body = Face(14);
        _small = Face(13);
        _heading = Face(17, FontStyle.Bold);
        _reading = Face(16);

        Controls.Add(new Label
        {
            Text = "文字识别", Font = _heading, Bounds = Box(15, 11, 150, 30),
            TextAlign = ContentAlignment.MiddleLeft
        });
        Controls.Add(new Label
        {
            Text = "本地离线", Font = _small, Bounds = Box(316, 14, 76, 24),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Accent, BackColor = Color.FromArgb(226, 246, 241)
        });

        var page = new Panel
        {
            Bounds = Box(16, 52, 376, 178), BackColor = Surface, Padding = new Padding(Px(12)),
            Anchor = horizontal | AnchorStyles.Top | AnchorStyles.Bottom
        };
        Controls.Add(page);
        _message = new Label
        {
            Dock = DockStyle.Fill, Text = "正在识别选区中的文字…", ForeColor = Accent,
            TextAlign = ContentAlignment.MiddleCenter
        };
        _result = new RichTextBox
        {
            AccessibleName = "识别结果", Dock = DockStyle.Fill, Font = _reading,
            BorderStyle = BorderStyle.None, BackColor = Surface, ForeColor = ForeColor,
            ReadOnly = true, DetectUrls = false, HideSelection = false, Visible = false,
            ScrollBars = RichTextBoxScrollBars.Vertical, WordWrap = true
        };
        page.Controls.AddRange([_result, _message]);

        _status = new Label
        {
            Bounds = Box(14, 232, 380, 30), Font = _small, ForeColor = Muted,
            Anchor = horizontal | AnchorStyles.Bottom, TextAlign = ContentAlignment.MiddleLeft,
            Text = "可随时返回编辑，当前截图会保留。"
        };
        Controls.Add(_status);

        Button AddButton(string text, int x, Color fill, Color ink, AnchorStyles anchor)
        {
            var button = new Button
            {
                Text = text, Bounds = Box(x, 266, 96, 34), Anchor = anchor,
                BackColor = fill, ForeColor = ink, FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            Controls.Add(button);
            return button;
        }

        var back = AddButton("返回编辑", 16, Surface, ForeColor, AnchorStyles.Bottom | AnchorStyles.Left);
        _selected = AddButton("复制所选", 192, Surface, Accent, bottomRight);
        _all = AddButton("复制全部", 296, Surface, Color.White, bottomRight);
        _selected.Enabled = _all.Enabled = false;
        back.Click += (_, _) => onBack();
        _selected.Click += (_, _) => Copy(false);
        _all.Click += (_, _) => Copy(true);
        _result.SelectionChanged += (_, _) => UpdateSelection();
        _result.KeyDown += (_, e) =>
        {
            if (e.KeyData == (Keys.Control | Keys.A))
                _result.SelectAll();
            else if (e.KeyData == (Keys.Control | Keys.C) || e.KeyData == (Keys.Control | Keys.Insert))
                Copy(false);
            else
                return;
            e.SuppressKeyPress = true;
        };
        ResumeLayout(true);
    }

    public void ShowResult(string? text)
    {
        bool found = !string.IsNullOrWhiteSpace(text);
        _result.Text = text ?? "";
        _result.Visible = found;
        _message.Visible = !found;
        _all.Enabled = found;
        _all.BackColor = found ? Accent : Surface;
        if (!found)
        {
            _selected.Enabled = false;
            _status.ForeColor = Muted;
            _message.ForeColor = text is null ? Warning : Muted;
            _message.Text = text is null ? "文字识别失败" : "未识别到文字";
            _status.Text = text is null ? "请检查本地模型和运行库，返回编辑后重试。" :
                "请返回编辑，框选清晰、完整的文字后重试。";
            return;
        }
        _result.Select(0, 0);
        _result.Focus();
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        int count = _result.SelectionLength;
        _selected.Enabled = count > 0;
        _status.ForeColor = Muted;
        _status.Text = count > 0 ? $"已选择 {count} 个字符，按 Ctrl+C 复制" :
            "拖动选择部分文字，或按 Ctrl+A 全选";
    }

    private void Copy(bool all)
    {
        string content = all ? _result.Text : _result.SelectedText;
        if (content.Length == 0) return;
        try
        {
            Outputs.CopyText(Handle, content);
            _status.ForeColor = Accent;
            _status.Text = all ? "已复制全部文字" : "已复制所选文字";
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException
            or ThreadStateException or InvalidOperationException)
        {
            _status.ForeColor = Warning;
            _status.Text = "剪贴板被占用或不可用，文字已保留，请稍后重试。";
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Color.FromArgb(190, 211, 212),
            ButtonBorderStyle.Solid);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _body.Dispose();
        _heading.Dispose();
        _small.Dispose();
        _reading.Dispose();
    }
}
