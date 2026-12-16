namespace WorKit;

internal sealed class ShortcutForm : Form
{
    private static readonly Color Accent = Color.FromArgb(0, 117, 106);
    private readonly Font _body = new("Microsoft YaHei UI", 10);
    private readonly Font _bold = new("Microsoft YaHei UI", 13, FontStyle.Bold);
    private readonly Label _value = new();
    private readonly Label _notice = new();
    private readonly Func<Hotkey, string?> _save;
    private readonly Button _apply;
    private Hotkey _choice;

    public ShortcutForm(Hotkey choice, string? warning, Func<Hotkey, string?> save)
    {
        _save = save;
        SuspendLayout();
        Font = _body;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "WorKit · 快捷键设置";
        ClientSize = new Size(438, 272);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowIcon = false;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(30, 50, 64);
        Controls.Add(new Label
        {
            Text = "全局截图快捷键", Bounds = new Rectangle(22, 18, 390, 30), Font = _bold
        });
        Controls.Add(new Label
        {
            Text = "直接按下新组合键，按 Enter 保存。", Bounds = new Rectangle(22, 51, 395, 26)
        });
        _value.Bounds = new Rectangle(24, 84, 390, 48);
        _value.Font = _bold;
        _value.ForeColor = Accent;
        _value.BackColor = Color.FromArgb(230, 247, 244);
        _value.TextAlign = ContentAlignment.MiddleCenter;
        _value.AccessibleName = "待保存的快捷键";
        Controls.Add(_value);
        _notice.Bounds = new Rectangle(22, 145, 394, 55);
        Controls.Add(_notice);
        MakeButton("恢复默认", 24, 94).Click += (_, _) => Choose(Hotkey.Default);
        var cancel = MakeButton("取消", 240, 80);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Click += (_, _) => Close();
        CancelButton = cancel;
        _apply = MakeButton("保存", 330, 84);
        _apply.BackColor = Accent;
        _apply.ForeColor = Color.White;
        _apply.Click += (_, _) =>
        {
            var error = _save(_choice);
            if (error == null) Close();
            else ShowInfo(error);
        };
        AcceptButton = _apply;
        Choose(choice);
        if (warning != null) ShowInfo(warning);
        ResumeLayout(true);
        ActiveControl = _apply;
    }

    private Button MakeButton(string title, int x, int width)
    {
        var button = new Button
        {
            Text = title, Bounds = new Rectangle(x, 212, width, 36),
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(239, 243, 245),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        Controls.Add(button);
        return button;
    }

    private void ShowInfo(string? error)
    {
        _notice.ForeColor = error == null ? Color.FromArgb(74, 96, 108) : Color.FromArgb(175, 57, 30);
        _notice.Text = error ??
            "字母或数字需搭配 Ctrl 或 Alt，可加 Shift。\r\n也可使用功能键 F1–F24，系统保留的 F12 除外。";
    }

    public void Choose(Hotkey key)
    {
        _choice = key;
        _value.Text = key.ToString().Replace("+", "  +  ");
        _apply.Enabled = true;
        ShowInfo(null);
        ActiveControl = _apply;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Enter or Keys.Escape or Keys.Tab or Keys.Space
            || keyData == (Keys.Shift | Keys.Tab) || keyData == (Keys.Alt | Keys.F4))
            return base.ProcessCmdKey(ref msg, keyData);
        if ((keyData & Keys.KeyCode) is Keys.ControlKey or Keys.ShiftKey or Keys.Menu)
            return true;
        if (Hotkey.TryCreate(keyData, out Hotkey key)) Choose(key);
        else
        {
            _apply.Enabled = false;
            ShowInfo("请使用 Ctrl 或 Alt 加字母、数字，或使用功能键。F12 为系统保留键。");
        }
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _body.Dispose();
            _bold.Dispose();
        }
    }
}
