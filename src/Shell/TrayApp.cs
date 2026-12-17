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
    private readonly HotkeyRegistration? _registration;
    private readonly System.Windows.Forms.Timer _delay = new() { Interval = 110 };
    private readonly HashSet<PinForm> _pins = [];
    private CaptureForm? _capture;
    private ShortcutForm? _settings;
    private Hotkey _configured;
    private string? _warning;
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
        _registration = new HotkeyRegistration(_window.Handle);
        _window.ShortcutPressed += id =>
        {
            if (!_registration.Matches(id)) return;
            if (_settings != null && _registration.Active is Hotkey key)
            {
                if (_settings.ContainsFocus) _settings.Choose(key);
                else _settings.Activate();
                return;
            }
            RequestCapture(_menu.Visible);
        };
        _configured = HotkeyStore.Read(out _warning);
        _warning = _registration.Apply(_configured, save: false) ?? _warning;

        _shoot.Click += (_, _) => RequestCapture(defer: true);
        _menu.Items.Add(_shoot);
        _menu.Items.Add("快捷键设置…", null, (_, _) => OpenSettings());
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
        if (_warning != null) _window.BeginInvoke((Action)OpenSettings);
    }

    private void UpdateLabels()
    {
        string label = _registration?.Active?.ToString() ?? "未注册";
        _shoot.ShortcutKeyDisplayString = label;
        _tray.Text = $"WorKit · 截图  {label}";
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
            _menu.Close();
            _delay.Start();
            return;
        }

        try
        {
            // Keep the pictures in the desktop snapshot, but remove transient
            // hover controls and release any mouse capture before freezing.
            if (_pins.Count != 0) PinForm.PrepareForCapture(_pins);
            _capture = new CaptureForm(ShowPin);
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

    private void ShowPin(Bitmap image, Rectangle bounds)
    {
        if (_exiting) throw new InvalidOperationException();
        var pin = new PinForm();
        try
        {
            _pins.Add(pin);
            pin.FormClosed += PinClosed;
            pin.ShowPicture(image, bounds);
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
        _settings = new ShortcutForm(_configured, _warning, key =>
        {
            string? error = _registration!.Apply(key, save: true);
            if (error == null)
            {
                _configured = key;
                _warning = null;
                UpdateLabels();
            }
            return error;
        });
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
        _registration?.Dispose();
        _capture?.Close();
        _settings?.Close();
        foreach (var pin in _pins.ToArray()) pin.Close();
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
        public event Action<IntPtr>? ShortcutPressed;

        public TrayWindow()
        {
            Text = "WorKit.Tray";
            ShowInTaskbar = false;
        }

        protected override void WndProc(ref Message m)
        {
            const int HotkeyMessage = 0x0312;
            if (m.Msg == HotkeyMessage) ShortcutPressed?.Invoke(m.WParam);
            else base.WndProc(ref m);
        }
    }
}
