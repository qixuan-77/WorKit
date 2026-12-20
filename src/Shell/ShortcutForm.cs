namespace WorKit;

internal sealed class ShortcutForm : SettingsDialog
{
    private readonly ClipboardController _controller;
    private readonly Panel[] _pages = [new(), new(), new(), new()];
    private readonly ActionButton[] _tabs = new ActionButton[4];
    private readonly ActionButton[] _fields = new ActionButton[2];
    private readonly Hotkey[] _keys;
    private readonly Label[] _states = new Label[2];
    private readonly Label _notice;
    private readonly ActionButton _save;
    private readonly CheckBox _record = new() { Text = "记录新复制的文字和图片", AutoSize = true };
    private PanelPosition _position;
    private readonly NumericUpDown _count = new() { Minimum = 1, Maximum = 5000, AccessibleName = "最多记录条数" };
    private readonly NumericUpDown _capacity = new() { Minimum = 1, Maximum = 8192, AccessibleName = "最大容量 MiB" };
    private readonly Label _usage;
    private readonly ActionButton _clearHistory;
    private readonly SettingsSlots _slots;
    private readonly CheckBox _aiPin = new() { Text = "AI 生成图片后自动显示浮窗", AutoSize = true };
    private readonly System.Windows.Forms.Timer _aiTimer = new() { Interval = 250 };
    private Action? _refreshAi;
    private int _target, _page;
    private bool _saving, _lastRecording;

    public ShortcutForm(ClipboardController controller, AiService? ai = null) : base("设置", new Size(760, 556))
    {
        _controller = controller;
        var current = controller.Settings;
        _keys = [current.Capture, current.History];
        StartPosition = FormStartPosition.CenterScreen;
        string[] names = ["全局快捷键", "剪贴板", "快捷粘贴", "AI 模型"];
        Symbol[] icons = [Symbol.Keyboard, Symbol.Clipboard, Symbol.Bolt, Symbol.Image];
        for (int i = 0; i < _pages.Length; i++)
        {
            int index = i;
            var tab = _tabs[i] = ButtonAt(this, names[i], new(24 + 140 * i, 15, 130, 38), glyph: icons[i]);
            tab.Click += (_, _) => SelectPage(index);
            _pages[i].Bounds = new Rectangle(24, 70, 712, 409);
            Controls.Add(_pages[i]);
        }
        LabelAt(this, "WorKit", new(633, 13, 104, 42), Heading, Theme.Accent).TextAlign = ContentAlignment.MiddleRight;
        Divider(this, 68, 760);
        Divider(this, 484, 760);
        _notice = LabelAt(this, "", new(23, 491, 502, 58), Small, Theme.Muted);
        var cancel = ButtonAt(this, "取消", new(543, 501, 88, 38));
        cancel.Click += (_, _) => Close();
        CancelButton = cancel;
        _save = ButtonAt(this, "保存", new(641, 501, 95, 38), primary: true);
        _save.Click += async (_, _) => await SaveAsync();
        AcceptButton = _save;

        var keys = _pages[0];
        LabelAt(keys, "全局快捷键", new(0, 13, 415, 38), Heading);
        LabelAt(keys, "选择要修改的功能，直接按下新组合键。按 Enter 保存。", new(0, 52, 700, 26), ink: Theme.Muted);
        ButtonAt(keys, "恢复默认", new(602, 18, 110, 34)).Click += (_, _) =>
        {
            _keys[0] = Hotkey.Default;
            _keys[1] = Hotkey.History;
            SelectKey(0);
        };
        for (int i = 0; i < 2; i++)
        {
            int index = i, y = 97 + 90 * i;
            Divider(keys, y, 712);
            LabelAt(keys, i == 0 ? "截图" : "剪贴板历史", new(0, y + 16, 190, 27), Bold);
            LabelAt(keys, i == 0 ? "框选并编辑截图" : "打开或收起历史面板", new(0, y + 43, 206, 26), Small, Theme.Muted);
            _fields[i] = ButtonAt(keys, "", new(222, y + 19, 295, 52));
            _fields[i].Font = Bold;
            _fields[i].Click += (_, _) => SelectKey(index);
            _fields[i].Enter += (_, _) => SelectKey(index);
            _states[i] = LabelAt(keys, "", new(534, y + 19, 174, 52), Small);
            _states[i].TextAlign = ContentAlignment.MiddleRight;
        }
        Divider(keys, 277, 712);
        LabelAt(keys, "组合键规则", new(0, 293, 350, 26), Bold);
        LabelAt(keys, "字母或数字需搭配 Ctrl 或 Alt，可加 Shift。也可使用功能键 F1～F24（F12 除外）。\r\nAlt+数字用于固定内容。Alt+F3～F12 及 Ctrl+V 已预留。", new(0, 323, 709, 62), ink: Theme.Muted);

        var clipboard = _pages[1];
        LabelAt(clipboard, "剪贴板历史", new(0, 13, 416, 38), Heading);
        _record.Checked = _lastRecording = current.Recording;
        _record.Location = new Point(3, 68);
        clipboard.Controls.Add(_record);
        LabelAt(clipboard, "暂停期间不采集新内容，恢复后只记录新的复制操作。", new(0, 94, 710, 30), Small, Theme.Muted);
        Divider(clipboard, 138, 712);
        _count.Value = current.MaxCount;
        _capacity.Value = current.MaxMiB;
        string[] labels = ["最多记录（条）", "最大容量（MiB）"];
        Control[] controls = [_count, _capacity];
        for (int i = 0; i < controls.Length; i++)
        {
            int x = i * 177;
            LabelAt(clipboard, labels[i], new(x, 155, 156, 28), Bold);
            controls[i].Bounds = new Rectangle(x + 2, 194, 148, 32);
            clipboard.Controls.Add(controls[i]);
        }
        LabelAt(clipboard, "面板弹出位置", new(354, 155, 346, 28), Bold);
        string[] positions = ["右侧", "左侧", "上方", "下方", "居中"];
        var buttons = positions.Select((title, i) => ButtonAt(clipboard, title, new(354 + 72 * i, 189, 66, 34))).ToArray();
        void Place(PanelPosition value)
        {
            _position = value;
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Primary = i == (int)value;
                buttons[i].Invalidate();
            }
        }
        foreach (var value in Enum.GetValues<PanelPosition>()) buttons[(int)value].Click += (_, _) => Place(value);
        Place(current.Position);
        LabelAt(clipboard, "超出任一限制会移除最早的普通记录。固定内容单独保留。", new(0, 236, 707, 28), Small, Theme.Muted);
        Divider(clipboard, 282, 712);
        LabelAt(clipboard, "当前用量", new(0, 304, 220, 28), Bold);
        _usage = LabelAt(clipboard, "", new(0, 334, 558, 30), ink: Theme.Muted);
        _clearHistory = ButtonAt(clipboard, "清空历史", new(596, 314, 116, 38), danger: true);
        _clearHistory.Click += async (_, _) =>
        {
            if (SettingsConfirm.Clear(this)) ShowNotice(await controller.ClearAsync());
        };
        var slots = _pages[2];
        LabelAt(slots, "快捷粘贴", new(0, 6, 154, 38), Heading);
        LabelAt(slots, "点击数字键位设置文字或图片。更改立即生效。", new(207, 8, 506, 36), Small, Theme.Muted)
            .TextAlign = ContentAlignment.MiddleRight;
        _slots = new SettingsSlots(controller, Bold, Small, EditSlot, Unbind)
        {
            Bounds = new Rectangle(0, 49, 712, 360)
        };
        slots.Controls.Add(_slots);
        _aiPin.Checked = current.AiPin;
        BuildAiPage(_pages[3], ai);
        controller.Store.Changed += HistoryChanged;
        controller.Updated += SettingsUpdated;
        SettingsUpdated();
        SelectPage(0);
        ResumeLayout(true);
        ActiveControl = _save;
    }

    private void BuildAiPage(Panel page, AiService? ai)
    {
        LabelAt(page, "本地 AI 模型", new(0, 13, 350, 38), Heading);
        LabelAt(page, "在本机理解文字与图片。选取截图后，可按描述生成统计图、流程图或架构图。",
            new(0, 52, 710, 28), ink: Theme.Muted);
        Divider(page, 96, 712);
        LabelAt(page, ai?.ModelName ?? "AI 服务不可用", new(0, 109, 310, 30), Bold);
        var info = ai == null ? "" : $"版本 {ai.ModelVersion}    ·    下载 {ai.DownloadBytes / 1073741824d:0.00} GiB";
        LabelAt(page, info, new(313, 109, 399, 30), Small, Theme.Muted).TextAlign = ContentAlignment.MiddleRight;
        var status = LabelAt(page, "", new(0, 143, 635, 48));
        var fraction = LabelAt(page, "", new(640, 143, 72, 48), Bold, Theme.Accent);
        fraction.TextAlign = ContentAlignment.MiddleRight;
        var progress = new ProgressBar { Bounds = new(2, 195, 708, 8), AccessibleName = "模型下载进度" };
        page.Controls.Add(progress);
        var install = ButtonAt(page, "下载模型", new(0, 218, 142, 38), primary: true);
        var verify = ButtonAt(page, "检查完整性", new(155, 218, 127, 38));
        var cancel = ButtonAt(page, "取消下载", new(295, 218, 116, 38));
        var delete = ButtonAt(page, "删除模型", new(596, 218, 116, 38), danger: true);
        LabelAt(page, "模型操作立即生效。关闭设置后继续下载，取消下载后可重试续传。",
            new(0, 262, 710, 30), Small, Theme.Muted);
        Divider(page, 306, 712);
        _aiPin.Location = new Point(3, 328);
        page.Controls.Add(_aiPin);
        LabelAt(page, "关闭后仍会自动复制。若生成期间复制了其他内容，请在生成窗口手动复制结果。",
            new(0, 359, 710, 30), Small, Theme.Muted);
        install.Enabled = verify.Enabled = delete.Enabled = progress.Visible = cancel.Visible = false;
        if (ai == null) return;

        void RefreshState()
        {
            var model = ai.Status;
            status.Text = model.Busy || model.Available ? model.Message :
                (model.Installed ? "不可用" : "未安装") + "  ·  " + model.Message;
            status.ForeColor = model.Available ? Theme.Accent :
                model.Busy || !model.Installed ? Theme.Muted : Theme.Warning;
            progress.Visible = model.Percent >= 0;
            progress.Value = Math.Clamp(model.Percent, 0, 100);
            fraction.Text = model.Percent >= 0 ? $"{progress.Value}%" : "";
            install.Text = model.Available ? "更新模型" : model.Installed ? "修复 / 重试" : "下载模型";
            install.Enabled = !model.Busy;
            cancel.Visible = model.CanCancel;
            verify.Enabled = delete.Enabled = !model.Busy && model.Installed;
        }
        async Task RunAsync(Func<Task> operation)
        {
            try
            {
                ShowNotice(_controller.Warning);
                Task pending = operation();
                RefreshState();
                await pending;
            }
            catch (OperationCanceledException) { /* The service exposes cancellation in Status. */ }
            catch (AiException ex) { ShowNotice(ex.Message); }
            catch (Exception) { ShowNotice("模型操作失败，请检查网络和本地目录权限后重试。"); }
            if (!IsDisposed) RefreshState();
        }
        install.Click += async (_, _) => await RunAsync(ai.InstallAsync);
        cancel.Click += (_, _) => ai.CancelDownload();
        verify.Click += async (_, _) => await RunAsync(ai.VerifyAsync);
        delete.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, "删除当前模型和未完成的下载？截图 AI 生图将停用，重新下载后可恢复。原有截图、OCR 和剪贴板功能不受影响。",
                "删除 AI 模型", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                await RunAsync(ai.DeleteAsync);
        };
        _refreshAi = RefreshState;
        _aiTimer.Tick += (_, _) => RefreshState();
    }

    private void SelectKey(int index)
    {
        _target = index;
        for (int i = 0; i < _fields.Length; i++)
        {
            var field = _fields[i];
            field.Selected = i == index;
            field.Text = _keys[i].ToString().Replace("+", "  +  ");
            field.AccessibleName = i == 0 ? "截图快捷键" : "剪贴板历史快捷键";
            field.Invalidate();
            var old = i == 0 ? _controller.Settings.Capture : _controller.Settings.History;
            var status = _keys[i] != old ? "待保存" : _controller.Status(i == 0 ? Hotkey.Screenshot : Hotkey.Panel);
            _states[i].Text = (i == index ? "正在录入   ·   " : "") + status;
            _states[i].ForeColor = status is "待保存" or "已注册" ? Theme.Accent : Theme.Warning;
        }
        _save.Enabled = _keys[0] != _keys[1];
        ShowNotice(!_save.Enabled ? "两个功能的快捷键不能重复，请更换其中一个。" : _controller.Warning);
    }

    internal void SelectPage(int index)
    {
        _page = index;
        _aiTimer.Enabled = index == 3 && _refreshAi != null;
        if (index == 3) _refreshAi?.Invoke();
        for (int i = 0; i < _tabs.Length; i++)
        {
            _pages[i].Visible = _tabs[i].Selected = i == index;
            _tabs[i].Invalidate();
        }
        if (index == 0) SelectKey(_target);
        else ShowNotice(_controller.Warning);
    }

    public void Choose(Hotkey key)
    {
        if (_page != 0 || _saving || !Enabled) return;
        _keys[_target] = key;
        SelectKey(_target);
        ActiveControl = _save;
    }

    private void ShowNotice(string? error)
    {
        if (IsDisposed) return;
        _notice.ForeColor = error == null ? Theme.Muted : Theme.Warning;
        _notice.Text = error ?? _page switch
        {
            1 => "内容在本机加密保存。复制敏感信息前，建议先暂停记录。",
            2 => "解除绑定会释放快捷键。普通历史中的同一内容仍会保留。",
            3 => "仅下载模型需要联网。点击「保存」应用浮窗设置。",
            _ => "如有冲突，请调整组合键或解除其他软件的占用。"
        };
    }

    internal async Task SaveAsync()
    {
        if (_saving) return;
        var value = new AppSettings(_keys[0], _keys[1], _record.Checked, (int)_count.Value,
            (int)_capacity.Value, _position, _aiPin.Checked);
        if ((_controller.Store.Entries.Count > value.MaxCount || _controller.Store.TotalBytes > value.MaxBytes) &&
            MessageBox.Show(this, "新上限会移除最早的普通历史记录。继续保存？", "调整历史容量",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _saving = true;
        _save.Enabled = false;
        var error = await _controller.SaveAsync(value);
        _saving = false;
        if (IsDisposed) return;
        if (error == null) Close();
        else { _save.Enabled = true; ShowNotice(error); }
    }

    private void SettingsUpdated()
    {
        if (IsDisposed) return;
        // A tray toggle takes effect immediately. A slot edit, by contrast, must
        // leave an unsaved change on the clipboard preferences page intact.
        if (_lastRecording != _controller.Settings.Recording)
            _record.Checked = _lastRecording = _controller.Settings.Recording;
        RefreshUsage();
        _slots.Reload();
    }

    private void HistoryChanged()
    {
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(RefreshUsage); }
        catch (InvalidOperationException) { /* Window already closed. */ }
    }

    private void RefreshUsage()
    {
        if (IsDisposed) return;
        var store = _controller.Store;
        _usage.Text = $"{store.Entries.Count} 条普通记录，已使用 {Theme.SizeOf(store.TotalBytes)}";
        _clearHistory.Enabled = store.Entries.Count > 0;
    }

    private void EditSlot(int digit)
    {
        using var editor = new SettingsEditor(_controller, digit);
        editor.ShowDialog(this);
        ShowNotice(_controller.Warning);
    }

    private async void Unbind(int digit)
    {
        if (MessageBox.Show(this, $"解除 Alt+{digit} 的绑定并移除此固定内容？", "解除绑定",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            ShowNotice(await _controller.BindAsync(digit, null));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_page != 0 || keyData is Keys.Escape or Keys.Tab or Keys.Space ||
            keyData == (Keys.Shift | Keys.Tab) || keyData == (Keys.Alt | Keys.F4))
            return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Enter) { _save.PerformClick(); return true; }
        if ((keyData & Keys.KeyCode) is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return true;
        if (Hotkey.TryCreate(keyData, out Hotkey key)) Choose(key);
        else ShowNotice("请按 Ctrl 或 Alt 加字母、数字，或使用功能键。F12 为系统保留键。");
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _aiTimer.Dispose();
            _controller.Store.Changed -= HistoryChanged;
            _controller.Updated -= SettingsUpdated;
        }
        base.Dispose(disposing);
    }
}
