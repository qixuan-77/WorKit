using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WorKit;

// Each window owns just one cropped, unscaled image. All gesture coordinates
// are physical screen pixels, including when the pointer crosses a monitor seam.
internal sealed class PinForm : Form
{
    private Bitmap? picture;
    private PinHit gesture, hover;
    private Rectangle initial;
    private Point anchor;
    private Rectangle[] screens = [];
    private bool renderFailed;

    public PinForm()
    {
        Text = "WorKit 浮图";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Opaque, true);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var style = base.CreateParams;
            style.ExStyle |= 0x80; // WS_EX_TOOLWINDOW, keep pins out of Alt+Tab.
            return style;
        }
    }

    private static Rectangle[] WorkAreas() => Screen.AllScreens.Select(s => s.WorkingArea).ToArray();

    internal void PreparePicture(Bitmap image, Rectangle selection)
    {
        Bounds = PinGeometry.KeepVisible(PinGeometry.Initial(selection), WorkAreas());
        picture = image;
    }

    public void ShowPicture(Bitmap image, Rectangle selection)
    {
        try
        {
            PreparePicture(image, selection);
            var bounds = Bounds;
            Show();
            Bounds = bounds;
            Update();
            if (!Visible || renderFailed) throw new InvalidOperationException();
        }
        catch
        {
            picture = null; // The caller still owns the bitmap on failure.
            throw;
        }
    }

    public static void PrepareForCapture(IEnumerable<PinForm> pins)
    {
        foreach (var pin in pins)
        {
            if (pin.Capture) pin.Capture = false;
            pin.SetHover(PinHit.None);
            // MouseLeave and the last resize may still have pending paint.
            pin.Update();
        }
        DwmFlush();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // Let WinForms update DeviceDpi, keep the bitmap's physical extent.
        e.Cancel = true;
        base.OnDpiChanged(e);
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x007e && Visible) // WM_DISPLAYCHANGE
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                screens = WorkAreas();
                Bounds = PinGeometry.KeepVisible(Bounds, screens);
            });
    }

    private PinHit Hit(Point point) => PinGeometry.Hit(ClientSize, point, DeviceDpi);

    private void SetHover(PinHit hit)
    {
        if (hover == hit) return;
        hover = hit;
        Cursor = hit switch
        {
            PinHit.Left or PinHit.Right => Cursors.SizeWE,
            PinHit.Top or PinHit.Bottom => Cursors.SizeNS,
            PinHit.TopLeft or PinHit.BottomRight => Cursors.SizeNWSE,
            PinHit.BottomLeft or PinHit.TopRight => Cursors.SizeNESW,
            PinHit.Close => Cursors.Hand,
            PinHit.Move => Cursors.SizeAll,
            _ => Cursors.Default
        };
        Invalidate(Rectangle.Inflate(PinGeometry.CloseButton(ClientSize, DeviceDpi), 2, 2));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || gesture != PinHit.None) return;
        Activate();
        BringToFront();
        Focus();
        initial = Bounds;
        anchor = PointToScreen(e.Location);
        // A taskbar on a shared edge isn't a gap between physical monitors.
        // Use work areas again when the gesture ends to keep a grab point.
        screens = Screen.AllScreens.Select(s => s.Bounds).ToArray();
        gesture = Hit(e.Location);
        SetHover(gesture);
        Capture = true;
    }

    private void DragTo(Point point)
    {
        if (gesture == PinHit.Close || picture == null) return;
        var delta = PointToScreen(point) - new Size(anchor);
        var next = PinGeometry.Drag(initial, delta, gesture, picture.Size);
        Bounds = PinGeometry.KeepVisible(next, screens);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (gesture is PinHit.None or PinHit.Close) SetHover(Hit(e.Location));
        else DragTo(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (gesture == PinHit.None) SetHover(PinHit.None);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (gesture == PinHit.None || e.Button != MouseButtons.Left) return;
        bool close = gesture == PinHit.Close && Hit(e.Location) == PinHit.Close;
        DragTo(e.Location);
        Capture = false;
        if (close) Close();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture || gesture == PinHit.None) return;
        bool resized = gesture is not (PinHit.Move or PinHit.Close);
        gesture = PinHit.None;
        Bounds = PinGeometry.KeepVisible(Bounds, WorkAreas());
        SetHover(Hit(PointToClient(Cursor.Position)));
        if (resized) Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape || !ContainsFocus) return base.ProcessCmdKey(ref msg, keyData);
        Close();
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (picture == null || renderFailed) return;
        try
        {
            var g = e.Graphics;
            var target = PinGeometry.ImageBounds(ClientSize, picture.Size);
            if (target != ClientRectangle) g.Clear(Color.FromArgb(31,49,62));
            if (target.Size == picture.Size) g.DrawImageUnscaled(picture, target.Location);
            else
            {
                g.InterpolationMode = gesture is PinHit.None or PinHit.Close or PinHit.Move
                    ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using var edges = new ImageAttributes();
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(picture, target, 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, edges);
            }
            if (hover != PinHit.None) DrawCloseButton(g);
        }
        catch (Exception ex) when (ex is ExternalException or OutOfMemoryException or ArgumentException)
        {
            // A GDI failure must not tear down the tray and other pictures.
            renderFailed = true;
            BeginInvoke(() => { if (!IsDisposed) Close(); });
        }
    }

    private void DrawCloseButton(Graphics g)
    {
        var r = PinGeometry.CloseButton(ClientSize, DeviceDpi);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(hover == PinHit.Close
            ? Color.FromArgb(211,68,63) : Color.FromArgb(222,22,36,49));
        g.FillEllipse(fill, r);
        using var stroke = new Pen(Color.White, Math.Max(1.5f, r.Width * 0.08f))
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int inset = (int)Math.Round(r.Width * 0.33);
        var cross = Rectangle.Inflate(r, -inset, -inset);
        g.DrawLine(stroke, cross.Left, cross.Top, cross.Right, cross.Bottom);
        g.DrawLine(stroke, cross.Left, cross.Bottom, cross.Right, cross.Top);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            picture?.Dispose();
            picture = null;
        }
        base.Dispose(disposing);
    }
}
