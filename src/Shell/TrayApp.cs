namespace WorKit;

internal sealed class TrayApp : ApplicationContext
{
    // A second launch only signals the original process. An early signal is kept
    // until that process has created its hidden window and started its UI loop.
    private readonly EventWaitHandle _showSettings;
    private readonly RegisteredWaitHandle? _requestListener;
    private readonly TrayWindow _window = new();
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false };
    private readonly ToolStripMenuItem _shoot = new("截图");
    private readonly NotifyIcon _tray = new();
    private readonly Icon? _icon;
    private readonly ToolStripMenuItem _history = new("剪贴板历史");
    private readonly ToolStripMenuItem _recording = new();
    private readonly HotkeyRegistration? _registration;
    private readonly ClipboardController? _controller;
    private readonly ClipboardMonitor? _monitor;
    private readonly PasteService? _paste;
    private readonly System.Windows.Forms.Timer _delay = new() { Interval = 110 };
    private readonly HashSet<PinForm> _pins = [];
    private readonly HashSet<AiPrompt> _prompts = [];
    private readonly AiService? _ai;
    private CaptureForm? _capture;
    private ShortcutForm? _settings;
    private HistoryPanel? _panel;
    private PasteTarget? _menuTarget;
    private bool _pasting;
    private string? _lastNotice;
    private long _noticeTime;
    private bool _settingsRequested;
    private bool _exiting;
    public bool IsPrimary { get; }

    public TrayApp()
    {
        _showSettings = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\WorKit.ShowSettings.v1", out bool first);
        IsPrimary = first;
        if (!first)
        {
            _showSettings.Set();
            return;
        }

        _window.FormClosing += (_, _) => Shutdown();
        _window.FormClosed += (_, _) => ExitThread();
        _registration = new HotkeyRegistration(new NativeHotkeys(_window.Handle));
        string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!IsLocal(local))
            local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string? root = IsLocal(local) ? Path.Combine(local!, "WorKit") : null;
        _controller = new ClipboardController(root, AppContext.BaseDirectory, _registration, Notify);
        _ai = new AiService(root);
        _monitor = new ClipboardMonitor(_controller.Store.Add, Notify, _controller.Settings.Recording);
        _paste = new PasteService(_monitor, Notify) { PasteHotkeyTaken = () => _registration.HasPasteKey };
        _controller.Updated += UpdateLabels;
        _window.ShortcutPressed += ShortcutPressed;

        _shoot.Click += (_, _) => RequestCapture(defer: true);
        _menu.Opening += (_, _) => _menuTarget = PasteTarget.Capture();
        _history.Click += (_, _) => _window.BeginInvoke(() => TogglePanel(_menuTarget));
        _recording.Click += (_, _) => _controller.ToggleRecording();
        _menu.Items.AddRange([_shoot, _history, _recording]);
        _menu.Items.Add("设置…", null, (_, _) => OpenSettings());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出 WorKit", null, (_, _) => _window.Close());
        _icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        _tray.Icon = _icon ?? SystemIcons.Application;
        _tray.ContextMenuStrip = _menu;
        _tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RequestCapture(defer: true);
        };
        UpdateLabels();
        _tray.Visible = true;
        _delay.Tick += (_, _) =>
        {
            _delay.Stop();
            RequestCapture(defer: false);
        };
        _requestListener = ThreadPool.RegisterWaitForSingleObject(_showSettings, (_, _) =>
        {
            try { _window.BeginInvoke((Action)OpenSettings); }
            catch (InvalidOperationException) { /* Message loop has ended. */ }
        }, null, Timeout.Infinite, executeOnlyOnce: false);
        if (_controller.Warning != null) _window.BeginInvoke((Action)OpenSettings);
    }

    private static bool IsLocal(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || !Path.IsPathRooted(path) ||
            path.Length < 3 || path[1] != ':') return false;
        try { return new DriveInfo(path[..3]).DriveType == DriveType.Fixed; }
        catch (Exception) { return false; }
    }

    private void Notify(string message)
    {
        if (_exiting || !_window.IsHandleCreated) return;
        try
        {
            _window.BeginInvoke(() =>
            {
                if (_exiting || (_lastNotice == message && Environment.TickCount64 - _noticeTime < 3000)) return;
                _lastNotice = message;
                _noticeTime = Environment.TickCount64;
                _tray.ShowBalloonTip(3500, "WorKit", message, ToolTipIcon.Info);
            });
        }
        catch (InvalidOperationException) { /* Window already destroyed. */ }
    }

    private void UpdateLabels()
    {
        if (_exiting) return;
        string capture = _registration!.Active(Hotkey.Screenshot)?.ToString() ?? "未注册";
        string panel = _registration.Active(Hotkey.Panel)?.ToString() ?? "未注册";
        _shoot.ShortcutKeyDisplayString = capture;
        _history.ShortcutKeyDisplayString = panel;
        bool enabled = _controller!.Settings.Recording;
        _recording.Text = enabled ? "暂停剪贴板记录" : "恢复剪贴板记录";
        if (_monitor!.Enabled != enabled) _monitor.Enabled = enabled;
        _tray.Text = $"WorKit · 截图 {capture} · 历史 {panel}" + (enabled ? "" : "（已暂停）");
    }

    private void ShortcutPressed(nint id, nint data)
    {
        if (_exiting || !_registration!.Resolve(id, out var binding)) return;
        if (((uint)data >> 16) != binding.Key.KeyCode || ((uint)data & 0xBFFF) != binding.Key.Modifiers) return;
        if (_settings?.ContainsFocus == true)
        {
            _settings.Choose(binding.Key);
            return;
        }
        if (_pasting || _capture != null || _panel is { Enabled: false } || _settings is { Enabled: false }) return;
        switch (binding.Action)
        {
            case Hotkey.Screenshot:
                RequestCapture(_menu.Visible || _panel != null);
                break;
            case Hotkey.Panel:
                TogglePanel(PasteTarget.Capture());
                break;
            default:
                if (_panel == null && _controller!.Store.Slot(binding.Action) is { } entry)
                    Paste(entry, PasteTarget.Capture(), null);
                break;
        }
    }

    private void TogglePanel(PasteTarget? target)
    {
        if (_exiting || _capture != null || _pasting || _delay.Enabled) return;
        if (_panel != null) { _panel.Close(); return; }
        if (_settings != null) { _settings.Activate(); return; }
        var area = (target == null ? Screen.FromPoint(Cursor.Position) : Screen.FromHandle(target.Window)).WorkingArea;
        _panel = new HistoryPanel(_controller!, entry => Paste(entry, target, _panel), OpenSettings);
        _panel.FormClosed += (_, _) => _panel = null;
        _panel.ShowAt(area);
    }

    private async void Paste(HistoryEntry entry, PasteTarget? target, HistoryPanel? panel)
    {
        if (_pasting || _exiting) return;
        _pasting = true;
        try
        {
            var content = await Task.Run(() => _controller!.Store.Read(entry));
            if (!_exiting)
                await _paste!.PasteAsync(target, content, panel);
        }
        catch (Exception) { Notify("无法读取或粘贴所选内容，请检查本地数据。"); }
        finally { _pasting = false; }
    }

    private void RequestCapture(bool defer)
    {
        if (_exiting || _capture != null || _delay.Enabled) return;
        if (_settings != null)
        {
            _settings.Activate();
            return;
        }
        if (defer)
        {
            _panel?.Close();
            _menu.Close();
            _delay.Start();
            return;
        }

        try
        {
            // Keep the pictures in the desktop snapshot, but remove transient
            // hover controls and release any mouse capture before freezing.
            if (_pins.Count != 0) PinForm.PrepareForCapture(_pins);
            _capture = new CaptureForm(ShowPin, StartAi, () => _ai!.Status);
            _capture.FormClosed += (_, _) =>
            {
                _capture = null;
                if (_settingsRequested && !_exiting)
                    _window.BeginInvoke((Action)OpenSettings);
            };
            _capture.Show();
        }
        catch (Exception)
        {
            _capture?.Dispose();
            _capture = null;
            MessageBox.Show("无法捕获当前桌面。请检查显示设置和可用内存后重试。",
                "WorKit · 截图失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void StartAi(Bitmap image, Rectangle bounds)
    {
        if (_exiting) throw new InvalidOperationException();
        var prompt = new AiPrompt(image, bounds, (picture, instruction, token, progress) =>
                ChartGenerator.GenerateAsync(_ai!, picture, instruction, token, progress),
            () => _controller!.Settings.AiPin, ShowPin, notify: Notify);
        try
        {
            _prompts.Add(prompt);
            prompt.FormClosed += (_, _) => _prompts.Remove(prompt);
            prompt.Show();
        }
        catch
        {
            _prompts.Remove(prompt);
            prompt.Dispose();
            throw;
        }
    }

    private void ShowPin(Bitmap image, Rectangle bounds)
    {
        if (_exiting) throw new InvalidOperationException();
        var pin = new PinForm();
        try
        {
            _pins.Add(pin);
            pin.FormClosed += PinClosed;
            pin.ShowPicture(image, bounds);
            // Another screenshot may have started while inference was running.
            _capture?.BringToFront();
        }
        catch
        {
            _pins.Remove(pin);
            pin.Dispose();
            throw;
        }
    }

    private void PinClosed(object? sender, FormClosedEventArgs e)
    {
        var pin = (PinForm)sender!;
        pin.FormClosed -= PinClosed;
        _pins.Remove(pin);
    }

    private void OpenSettings()
    {
        if (_exiting) return;
        if (_capture != null)
        {
            _settingsRequested = true;
            return;
        }
        _settingsRequested = false;
        _delay.Stop();
        if (_settings != null)
        {
            _settings.Activate();
            return;
        }
        _panel?.Close();
        _settings = new ShortcutForm(_controller!, _ai);
        _settings.FormClosed += (_, _) => _settings = null;
        _settings.Show();
        _settings?.Activate();
    }

    private void Shutdown()
    {
        if (_exiting) return;
        _exiting = true;
        _requestListener?.Unregister(null);
        _delay.Stop();
        _tray.Visible = false;
        _paste?.Dispose();
        _monitor?.Dispose();
        _panel?.Close();
        _capture?.Close();
        _settings?.Close();
        foreach (var prompt in _prompts.ToArray()) prompt.Close();
        _ai?.Dispose();
        foreach (var pin in _pins.ToArray()) pin.Close();
        _controller?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Shutdown();
            _delay.Dispose();
            _tray.Dispose();
            _icon?.Dispose();
            _menu.Dispose();
            _window.Dispose();
            _showSettings.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class TrayWindow : Form
    {
        public event Action<nint, nint>? ShortcutPressed;

        [System.Runtime.InteropServices.DllImport("user32")]
        private static extern bool InSendMessage();

        public TrayWindow()
        {
            Text = "WorKit.Tray";
            ShowInTaskbar = false;
        }

        protected override void WndProc(ref Message m)
        {
            const int HotkeyMessage = 0x0312;
            if (m.Msg == HotkeyMessage && !InSendMessage()) ShortcutPressed?.Invoke(m.WParam, m.LParam);
            else base.WndProc(ref m);
        }
    }
}
