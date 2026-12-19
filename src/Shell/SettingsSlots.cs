namespace WorKit;

internal static class SettingsConfirm
{
    public static bool Clear(IWin32Window owner) =>
        MessageBox.Show(owner, "清空全部普通历史记录？固定内容和当前系统剪贴板会保留。", "清空历史",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public static bool Replace(IWin32Window owner, int digit, HistoryEntry? old)
    {
        if (old == null) return true;
        var kind = old.IsImage ? "图片" : "文字";
        return MessageBox.Show(owner, $"替换 Alt+{digit} 当前绑定的{kind}？\r\n\r\n{Theme.Summary(old)}",
            "替换固定内容", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }
}

// Both the binding dialog and the settings page use the same live slot descriptions.
internal sealed class SettingsSlots : Panel
{
    private readonly ClipboardController _controller;
    private readonly Label[] _summary = new Label[10], _state = new Label[10];
    private readonly PictureBox[] _icons = new PictureBox[10];
    private readonly ActionButton[] _keys = new ActionButton[10];
    private readonly ActionButton?[] _remove = new ActionButton?[10];

    public SettingsSlots(ClipboardController controller, Font bold, Font small, Action<int> choose, Action<int>? unbind)
    {
        _controller = controller;
        DoubleBuffered = true;
        Size = new Size(712, 360);
        for (int i = 0; i < 10; i++)
        {
            int digit = i, x = i % 2 * 365, y = i / 2 * 72;
            var key = _keys[i] = new ActionButton($"Alt+{i}")
            {
                Bounds = new Rectangle(x, y + 13, 75, 44), Font = bold
            };
            key.Click += (_, _) => choose(digit);
            var image = _icons[i] = new PictureBox
            {
                Bounds = new Rectangle(x + 85, y + 13, 45, 44), SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand
            };
            var state = _state[i] = new Label
            {
                Bounds = new Rectangle(x + 136, y + 10, 144, 25), Font = small,
                TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand
            };
            var summary = _summary[i] = new Label
            {
                Bounds = new Rectangle(x + 136, y + 35, unbind == null ? 208 : 152, 25), Font = small,
                TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand, AutoEllipsis = true, UseMnemonic = false
            };
            image.Click += (_, _) => choose(digit);
            state.Click += (_, _) => choose(digit);
            summary.Click += (_, _) => choose(digit);
            Controls.AddRange([key, image, state, summary,
                new Panel { Bounds = new Rectangle(x, y, 347, 1), BackColor = Theme.Line }]);
            if (unbind == null) continue;
            var remove = _remove[i] = new ActionButton("解除")
            {
                Bounds = new Rectangle(x + 292, y + 18, 55, 34), Font = small, Danger = true,
                AccessibleName = $"解除 Alt+{digit}"
            };
            remove.Click += (_, _) => unbind(digit);
            Controls.Add(remove);
        }
        Reload();
    }

    public void Reload()
    {
        for (int i = 0; i < 10; i++)
        {
            var entry = _controller.Store.Slot(i);
            var status = _controller.Status(i);
            _icons[i].Image?.Dispose();
            _icons[i].Image = Theme.Thumbnail(entry);
            _icons[i].Visible = entry?.IsImage == true;
            _keys[i].Selected = entry != null;
            _keys[i].Invalidate();
            string kind = entry?.IsImage == true ? "图片" : "文字";
            _state[i].Text = entry == null ? "未绑定" : $"{kind}  ·  {status}";
            _state[i].ForeColor = entry == null ? Theme.Muted : status == "已注册" ? Theme.Accent : Theme.Warning;
            _summary[i].Text = entry == null ? "点击设置" : Theme.Summary(entry);
            _summary[i].ForeColor = entry == null ? Theme.Muted : Theme.Ink;
            int x = entry?.IsImage == true ? _icons[i].Right + _icons[i].Width / 8 : _icons[i].Left;
            foreach (var label in new[] { _summary[i], _state[i] })
                label.SetBounds(x, label.Top, label.Right - x, label.Height);
            if (_remove[i] is { } remove) remove.Enabled = entry != null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            foreach (var picture in _icons) picture.Image?.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class SettingsBinding : SettingsDialog
{
    private readonly ClipboardController _controller;
    private readonly HistoryEntry _source;
    private readonly Label _notice;
    private readonly SettingsSlots _slots;
    public SettingsBinding(ClipboardController controller, HistoryEntry source) : base("绑定快捷键", new Size(760, 515))
    {
        _controller = controller;
        _source = source;
        LabelAt(this, "选择一个快捷键", new(24, 11, 635, 39), Heading);
        LabelAt(this, $"待绑定的{(source.IsImage ? "图片" : "文字")}    {Theme.Summary(source)}",
            new(24, 52, 710, 28), ink: Theme.Muted);
        _slots = new SettingsSlots(controller, Bold, Small, Bind, null) { Location = new Point(24, 92) };
        Controls.Add(_slots);
        _notice = LabelAt(this, "绑定后，清空普通历史不会删除这份固定内容。", new(24, 461, 590, 34), Small, Theme.Muted);
        var cancel = ButtonAt(this, "取消", new(642, 460, 94, 36));
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        ResumeLayout(true);
    }

    private async void Bind(int digit)
    {
        var old = _controller.Store.Slot(digit);
        if (old?.Id == _source.Id && _controller.Status(digit) == "已注册") { Close(); return; }
        if (!SettingsConfirm.Replace(this, digit, old)) return;
        _slots.Enabled = false;
        string? error;
        try
        {
            var content = await Task.Run(() => _controller.Store.Read(_source));
            if (IsDisposed || !Visible) return;
            error = await _controller.BindAsync(digit, content);
        }
        catch (Exception) { error = "此记录已被移除或无法读取，请重新选择。"; }
        if (IsDisposed) return;
        if (error == null) { Close(); return; }
        _slots.Enabled = true;
        _slots.Reload();
        _notice.ForeColor = Theme.Warning;
        _notice.Text = error;
    }
}

internal sealed class SettingsEditor : SettingsDialog
{
    private readonly ClipboardController _controller;
    private readonly int _digit;
    private readonly TextBox _text = new()
    {
        Multiline = true, AcceptsReturn = true, AcceptsTab = true, ScrollBars = ScrollBars.Both,
        WordWrap = false, MaxLength = 0, AccessibleName = "固定文字", BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "直接输入多行文字，或从历史中选择内容。"
    };
    private readonly PictureBox _picture = new()
    {
        SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Surface, Visible = false, AccessibleName = "固定图片"
    };
    private readonly Label _notice;
    private readonly ActionButton _save, _history, _write;
    private ClipContent? _content;

    public SettingsEditor(ClipboardController controller, int digit) : base($"编辑 Alt+{digit}", new Size(624, 440))
    {
        _controller = controller;
        _digit = digit;
        LabelAt(this, $"Alt+{digit}    固定内容", new(22, 19, 266, 39), Heading);
        _write = ButtonAt(this, "输入文字", new(341, 20, 115, 36));
        _write.Click += (_, _) => { ShowText(""); _text.Focus(); };
        _history = ButtonAt(this, "从历史选择", new(466, 20, 135, 36));
        _history.Click += async (_, _) =>
        {
            using var picker = new SettingsPicker(controller.Store);
            if (picker.ShowDialog(this) == DialogResult.OK && picker.Selection is { } entry) await LoadEntry(entry);
        };
        _picture.Bounds = _text.Bounds = new Rectangle(24, 83, 576, 249);
        Controls.AddRange([_text, _picture]);
        _notice = LabelAt(this, "保存后立即生效。", new(22, 338, 580, 36), Small, Theme.Muted);
        var cancel = ButtonAt(this, "取消", new(410, 382, 90, 36));
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        _save = ButtonAt(this, "保存", new(510, 382, 90, 36), primary: true);
        _save.Click += async (_, _) => await SaveAsync();
        ResumeLayout(true);
        Shown += async (_, _) =>
        {
            if (controller.Store.Slot(digit) is { } existing) await LoadEntry(existing);
            else ShowText("");
        };
    }

    private void ShowText(string value)
    {
        _picture.Visible = false;
        _picture.Image?.Dispose();
        _picture.Image = null;
        _text.Text = value.ReplaceLineEndings();
        _text.Visible = true;
        _write.Enabled = false;
        _notice.ForeColor = Theme.Muted;
        _notice.Text = "保留空格和缩进，可使用 Enter 换行。";
        _text.Focus();
    }

    private async Task LoadEntry(HistoryEntry entry)
    {
        _write.Enabled = _history.Enabled = _save.Enabled = _text.Enabled = false;
        _notice.Text = "正在读取…";
        Bitmap? image = null;
        try
        {
            var content = await Task.Run(() =>
            {
                var data = _controller.Store.Read(entry);
                if (data.Png != null) image = data.DecodeImage();
                return data;
            });
            if (IsDisposed) return;
            _content = content;
            if (content.Text is { } value) ShowText(value);
            else
            {
                _text.Visible = false;
                _picture.Image?.Dispose();
                _picture.Image = image;
                image = null;
                _picture.Visible = true;
                _notice.ForeColor = Theme.Muted;
                _notice.Text = $"图片    {Theme.Summary(entry)}    ·    {Theme.SizeOf(entry.Bytes)}";
            }
        }
        catch (Exception)
        {
            if (IsDisposed) return;
            _notice.Text = "无法读取此内容，请重新选择。";
            _notice.ForeColor = Theme.Warning;
        }
        finally
        {
            image?.Dispose();
            if (!IsDisposed)
            {
                _history.Enabled = _save.Enabled = _text.Enabled = true;
                _write.Enabled = _picture.Visible;
            }
        }
    }

    private async Task SaveAsync()
    {
        ClipContent? selected = _content;
        if (_text.Visible)
        {
            var text = _text.Text;
            if (text.Length == 0) { _notice.Text = "请输入文字或选择一条历史记录。"; return; }
            try
            {
                if (_content?.Text?.ReplaceLineEndings() != text) selected = ClipContent.FromText(text);
            }
            catch (Exception) { _notice.Text = "内容过大或格式无效。"; return; }
        }
        if (selected == null || !SettingsConfirm.Replace(this, _digit, _controller.Store.Slot(_digit))) return;
        _save.Enabled = false;
        var error = await _controller.BindAsync(_digit, selected);
        if (IsDisposed) return;
        if (error == null) { Close(); return; }
        _save.Enabled = true;
        _notice.ForeColor = Theme.Warning;
        _notice.Text = error;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture.Image?.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class SettingsPicker : SettingsDialog
{
    public HistoryEntry? Selection { get; private set; }

    public SettingsPicker(HistoryStore store) : base("选择历史记录", new Size(514, 490))
    {
        LabelAt(this, "单击选择文字或图片", new(20, 9, 370, 40), Bold);
        var list = new HistoryList(manage: false) { Bounds = new Rectangle(8, 60, 498, 421) };
        Controls.Add(list);
        list.Chosen += (entry, _) => { Selection = entry; DialogResult = DialogResult.OK; };
        var cancel = ButtonAt(this, "取消", new(416, 12, 80, 32));
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        Divider(this, 54, 514);
        ResumeLayout(true);
        Shown += (_, _) =>
        {
            list.SetScale(DeviceDpi / 96f);
            list.RefreshEntries(store);
            list.Focus();
        };
    }
}
