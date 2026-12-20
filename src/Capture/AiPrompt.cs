namespace WorKit;

// One independent operation per selection. No prompt history or frozen screen
// is held by the AI service. Keep an undelivered result until the user closes it.
internal sealed class AiPrompt : SettingsDialog
{
    internal delegate Task<Bitmap> Generate(Bitmap image, string instruction, CancellationToken token,
        IProgress<string> progress);
    internal delegate Task<bool> Copy(Bitmap image, nint owner, uint expected, CancellationToken token);

    private readonly Rectangle _selection;
    private readonly Generate _generate;
    private readonly Func<bool> _pinEnabled;
    private readonly Action<Bitmap, Rectangle> _pin;
    private readonly Func<uint> _sequence;
    private readonly Copy _copy;
    private readonly Action<string>? _notify;
    private readonly InstructionBox _input = new()
    {
        Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical,
        ImeMode = ImeMode.On, MaxLength = 1024, BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "例如，按销售额从高到低绘制横向条形图"
    };
    private readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Surface };
    private readonly Label _status, _heading;
    private readonly ActionButton _submit, _cancel;
    private Bitmap? _source, _result;
    private CancellationTokenSource? _operation;
    private bool _retryPin;

    public AiPrompt(Bitmap source, Rectangle selection, Generate generate, Func<bool> pinEnabled,
        Action<Bitmap, Rectangle> pin, Func<uint>? sequence = null, Copy? copy = null,
        Action<string>? notify = null)
        : base("AI 生图", new Size(508, 258))
    {
        _selection = selection;
        _generate = generate;
        _pinEnabled = pinEnabled;
        _pin = pin;
        _sequence = sequence ?? ClipboardNative.GetClipboardSequenceNumber;
        _copy = copy ?? ClipboardNative.CopyImageAsync;
        _notify = notify;
        StartPosition = FormStartPosition.Manual;
        Location = Screen.FromRectangle(selection).WorkingArea.Location;
        TopMost = true;
        MinimizeBox = true;
        _heading = LabelAt(this, "把选区生成图表", new Rectangle(20, 12, 260, 35), Heading);
        LabelAt(this, "仅在本机处理", new Rectangle(401, 15, 96, 30), Small, Theme.Accent);
        _preview.Bounds = new Rectangle(20, 58, 108, 78);
        _input.Bounds = new Rectangle(140, 58, 348, 78);
        _input.AccessibleName = "图表生成要求";
        Controls.AddRange([_preview, _input]);
        _status = LabelAt(this, "支持表格、含数据的文字、统计图、流程图和架构图。", new Rectangle(20, 140, 468, 48),
            Small, Theme.Muted);
        _cancel = ButtonAt(this, "取消", new Rectangle(215, 199, 92, 38));
        _submit = ButtonAt(this, "生成   Ctrl+Enter", new Rectangle(319, 199, 169, 38), primary: true);
        _submit.Click += (_, _) => Submit();
        _cancel.Click += (_, _) => CancelOrClose();
        _input.TextChanged += (_, _) => UpdateActions();
        _input.NativeTextSet += UpdateActions;
        ActiveControl = _input;
        UpdateActions();
        ResumeLayout(true);
        _preview.Image = Preview(source);
        _source = source;
    }

    // Only the thumbnail can be painted while the worker owns the bitmap.
    private static Bitmap Preview(Bitmap image)
    {
        var size = PinGeometry.ImageBounds(new Size(324, 234), image.Size).Size;
        return new Bitmap(image, size);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var work = Screen.FromRectangle(_selection).WorkingArea;
        Bounds = Desktop.Place(work, Size, Rectangle.Intersect(work, _selection), LogicalToDeviceUnits(10));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        _input.Focus();
    }

    private sealed class InstructionBox : TextBox
    {
        internal bool Composing { get; private set; }
        internal event Action? NativeTextSet;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x010D) Composing = true; // WM_IME_STARTCOMPOSITION
            base.WndProc(ref m);
            // Windows omits EN_CHANGE for WM_SETTEXT on a multiline edit.
            // Also synchronize the action after an accessibility tool fills it.
            if (m.Msg == 0x000C) NativeTextSet?.Invoke();
            if (m.Msg is 0x010E or 0x0008) Composing = false; // WM_IME_ENDCOMPOSITION or WM_KILLFOCUS
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_input.Composing)
        {
            if (keyData == Keys.Escape) { CancelOrClose(); return true; }
            if (keyData == (Keys.Control | Keys.Enter) && _result == null) { Submit(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void CancelOrClose()
    {
        if (_operation == null) Close();
        else
        {
            _cancel.Enabled = false;
            _status.Text = "正在取消…";
            _operation.Cancel();
        }
    }

    private void UpdateActions()
    {
        bool busy = _operation != null;
        _input.ReadOnly = busy || _result != null;
        _submit.Enabled = !busy && (_result != null || !string.IsNullOrWhiteSpace(_input.Text));
        _cancel.Text = busy ? "取消任务" : _result != null ? "关闭" : "取消";
        _cancel.Enabled = true;
    }

    private void Warn(string message)
    {
        _status.Text = message;
        _status.ForeColor = Theme.Warning;
    }

    private async void Submit()
    {
        if (_operation != null || !_submit.Enabled || _input.Composing || IsDisposed) return;
        using var operation = _operation = new CancellationTokenSource();
        var token = operation.Token;
        try
        {
            var expected = _sequence();
            UpdateActions();
            _status.ForeColor = Theme.Accent;
            TopMost = false;
            if (_retryPin)
            {
                if (PinResult(keepCopy: false)) Close();
                else Warn("图片已复制，仍无法显示浮窗。请检查可用内存。");
                return;
            }
            bool automatic = _result == null;
            if (automatic)
            {
                _status.Text = "正在准备本地模型…";
                var progress = new Progress<string>(message =>
                {
                    if (_operation == operation && !token.IsCancellationRequested && _result == null)
                        _status.Text = message;
                });
                _result = await _generate(_source!, _input.Text.Trim(), token, progress);
                token.ThrowIfCancellationRequested();
            }
            _status.Text = "已生成，正在复制图片…";
            bool copied = false;
            string warning = "剪贴板已有新内容，未覆盖。可手动复制生成图片。";
            try { copied = await _copy(_result!, Handle, expected, token); }
            catch (Exception) { warning = "剪贴板正忙或写入失败。请稍后手动复制生成图片。"; }
            token.ThrowIfCancellationRequested();
            bool showPin = automatic && _pinEnabled();
            bool pinFailed = showPin && !PinResult(keepCopy: !copied);
            if (copied && !pinFailed)
            {
                if (automatic && !showPin) _notify?.Invoke("AI 图表已生成并复制。");
                Close();
                return;
            }

            // Pinning and copying succeed independently. Retry only the failed
            // action, never rerun inference or publish a second automatic copy.
            _retryPin = copied;
            _submit.Text = copied ? "重试浮窗" : "复制生成图片";
            _heading.Text = "图表已生成";
            Warn(copied ? "图片已复制，但无法显示浮窗。可以重试。" :
                warning + (pinFailed ? " 未能显示浮窗。" : ""));
            if (automatic)
            {
                // A successful topmost pin can overlap a normal progress window.
                // Keep the recovery action accessible, even if it was minimized.
                if (!copied && showPin && !pinFailed) TopMost = true;
                Text = "WorKit · 图表已生成";
                _notify?.Invoke(copied ? "图表已复制，可在生图窗口重试浮窗。" :
                    "图表已生成，请在生图窗口手动复制。");
                _source?.Dispose();
                _source = null;
                var original = _preview.Image;
                _preview.Image = Preview(_result!);
                original?.Dispose();
            }
        }
        catch (Exception ex) when (!IsDisposed)
        {
            if (_source != null)
            {
                _result?.Dispose();
                _result = null;
                _submit.Text = "重试   Ctrl+Enter";
            }
            Warn(token.IsCancellationRequested ? "已取消。" : ex switch
            {
                InvalidDataException or AiException => ex.Message,
                OutOfMemoryException => "可用内存不足。请关闭其他程序后重试。",
                TimeoutException => "本地推理超时。请缩小选区后重试。",
                _ => "无法生成或显示图表，请检查选区和指令后重试。"
            });
        }
        catch (Exception) when (IsDisposed) { /* Closed while waiting for the worker. */ }
        finally
        {
            _operation = null;
            if (IsDisposed) ReleaseImages();
            else UpdateActions();
        }
    }

    private bool PinResult(bool keepCopy)
    {
        Bitmap? clone = null;
        try
        {
            var bounds = PinGeometry.Generated(_result!.Size, _selection, Screen.FromRectangle(_selection).WorkingArea);
            if (keepCopy) clone = (Bitmap)_result.Clone();
            _pin(clone ?? _result, bounds);
            if (!keepCopy) _result = null;
            return true;
        }
        catch (Exception) { clone?.Dispose(); return false; }
    }

    private void ReleaseImages()
    {
        _source?.Dispose();
        _source = null;
        _result?.Dispose();
        _result = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _operation?.Cancel();
            if (_operation == null) ReleaseImages();
            _preview.Image?.Dispose();
            _preview.Image = null;
        }
        base.Dispose(disposing);
    }
}
