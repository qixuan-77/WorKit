using System.Runtime.InteropServices;

namespace WorKit;

internal sealed partial class CaptureForm : Form
{
    private enum Mode { Idle, Select, Move, Resize, Draw }
    [Flags] private enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }
    private readonly Rectangle desktop = SystemInformation.VirtualScreen;
    private readonly Display[] displays;
    private readonly Bitmap frozen;
    private readonly CanvasModel canvas;
    private readonly EditBar bar = new();
    private readonly Action<Bitmap, Rectangle> showPin;
    private readonly Action<Bitmap, Rectangle> startAi;
    private readonly Func<AiStatus> aiStatus;
    private readonly System.Windows.Forms.Timer availability = new() { Interval = 600 };
    private readonly List<Point> path = [];
    private Display current;
    private Mode mode;
    private Edge edge;
    private Rectangle selection, initial;
    private Point anchor, mouse;
    private bool HasSelection => selection.Width > 0 && selection.Height > 0;
    private bool hidden;
    private bool BarVisible => !hidden && HasSelection && mode == Mode.Idle && ocrPanel == null;

    public CaptureForm(Action<Bitmap, Rectangle> showPin, Action<Bitmap, Rectangle> startAi, Func<AiStatus> aiStatus)
    {
        this.showPin = showPin;
        this.startAi = startAi;
        this.aiStatus = aiStatus;
        availability.Tick += (_, _) => RefreshAi();
        Text = "WorKit · 截图";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.Opaque | ControlStyles.StandardDoubleClick, true);
        Bounds = desktop;
        displays = Desktop.Displays(desktop);
        mouse = Cursor.Position - new Size(desktop.Location);
        current = Desktop.Nearest(displays, mouse);
        Cursor = Cursors.Cross;
        frozen = Desktop.Freeze(desktop);
        try { canvas = new CanvasModel(frozen); }
        catch { frozen.Dispose(); throw; }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = desktop;
        BringToFront();
        Activate();
        SetForegroundWindow(Handle);
        RefreshAi();
        availability.Start();
    }

    private void RefreshAi()
    {
        var status = aiStatus();
        if (!bar.SetAi(status.Available, status.Message) || !BarVisible) return;
        Cursor = CursorAt(mouse);
        Invalidate();
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    protected override void WndProc(ref Message m)
    {
        // Display geometry is immutable for the lifetime of one capture.
        if (Visible && m.Msg is 0x007e or 0x02e0)
        {
            BeginInvoke(() => { if (!IsDisposed) Close(); });
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            recognition?.Cancel();
            availability.Dispose();
            canvas?.Dispose();
            frozen?.Dispose();
            editorFont?.Dispose();
        }
        base.Dispose(disposing);
    }

    private Edge HitEdge(Point p)
    {
        if (!HasSelection) return Edge.None;
        if (selection.Contains(p) && bar.Tool != Tool.Select) return Edge.None;
        int d = (int)Math.Round(5 * Desktop.Nearest(displays, p).Scale);
        if (!Rectangle.Inflate(selection, d + 1, d + 1).Contains(p)) return Edge.None;
        int left = Math.Abs(p.X - selection.Left), right = Math.Abs(p.X - selection.Right);
        int top = Math.Abs(p.Y - selection.Top), bottom = Math.Abs(p.Y - selection.Bottom);
        Edge h = Math.Min(left,right) > d ? Edge.None : left < right ? Edge.Left : Edge.Right;
        Edge v = Math.Min(top,bottom) > d ? Edge.None : top < bottom ? Edge.Top : Edge.Bottom;
        if (selection.Contains(p))
        {
            if (Math.Min(left,right) >= selection.Width / 3) h = Edge.None;
            if (Math.Min(top,bottom) >= selection.Height / 3) v = Edge.None;
        }
        return h | v;
    }

    private Cursor CursorAt(Point p)
    {
        if (BarVisible && bar.Bounds.Contains(p))
            return bar.Hit(p) == EditBar.Ai && !bar.AiEnabled ? Cursors.Default : Cursors.Hand;
        if (mode == Mode.Move) return Cursors.SizeAll;
        if (mode == Mode.Idle || mode == Mode.Resize)
        {
            var grip = mode == Mode.Resize ? edge : HitEdge(p);
            if (grip is Edge.Left or Edge.Right) return Cursors.SizeWE;
            if (grip is Edge.Top or Edge.Bottom) return Cursors.SizeNS;
            if (grip != Edge.None)
                return grip == (Edge.Left | Edge.Top) || grip == (Edge.Right | Edge.Bottom)
                    ? Cursors.SizeNWSE : Cursors.SizeNESW;
            if (selection.Contains(p) && bar.Tool == Tool.Select) return Cursors.SizeAll;
            if (selection.Contains(p) && bar.Tool == Tool.Text) return Cursors.IBeam;
        }
        return Cursors.Cross;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (ocrPanel != null || mode != Mode.Idle) return;
        if (e.Button == MouseButtons.Right)
        {
            CommitText();
            if (bar.Tool != Tool.Select) Choose(0);
            else Close();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        mouse = e.Location;
        bool writing = editor != null;
        CommitText();
        Focus();
        if (BarVisible && bar.Bounds.Contains(mouse))
        {
            int id = bar.Hit(mouse);
            if (id >= 0) Command(id);
            return;
        }
        if (writing) return;
        anchor = mouse;
        initial = selection;
        edge = HitEdge(anchor);
        if (edge != Edge.None) mode = Mode.Resize;
        else if (!selection.Contains(anchor))
        {
            mode = Mode.Select;
            anchor = Boundary(anchor);
            hidden = false;
            selection = new Rectangle(anchor, Size.Empty);
            bar.Choose(0);
        }
        else if (bar.Tool == Tool.Select)
        {
            if (e.Clicks > 1) { Finish(EditBar.Done); return; }
            mode = Mode.Move;
        }
        else if (bar.Tool == Tool.Text) { StartText(anchor); return; }
        else
        {
            mode = Mode.Draw;
            path.Clear();
            path.Add(anchor);
        }
        Capture = true;
        Invalidate();
    }

    private Point Boundary(Point p)
    {
        return Desktop.Endpoint(p, ClientRectangle, displays);
    }

    private void DragTo(Point p)
    {
        var end = Boundary(p);
        switch (mode)
        {
            case Mode.Select: selection = Geometry.Between(anchor, end); break;
            case Mode.Move:
                selection = Geometry.Move(initial, new Point(p.X - anchor.X, p.Y - anchor.Y), ClientRectangle);
                break;
            case Mode.Resize:
                int x = end.X - anchor.X, y = end.Y - anchor.Y;
                Point a = new(initial.Left + (edge.HasFlag(Edge.Left) ? x : 0),
                    initial.Top + (edge.HasFlag(Edge.Top) ? y : 0));
                Point b = new(initial.Right + (edge.HasFlag(Edge.Right) ? x : 0),
                    initial.Bottom + (edge.HasFlag(Edge.Bottom) ? y : 0));
                selection = Geometry.Between(Geometry.Clamp(a, ClientRectangle), Geometry.Clamp(b, ClientRectangle));
                break;
            case Mode.Draw:
                var dot = Geometry.Clamp(end, selection);
                if (path[^1] != dot)
                {
                    if (bar.Tool != Tool.Pen && path.Count > 1) path[1] = dot;
                    else path.Add(dot);
                }
                break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        if (ocrPanel != null) { Cursor = Cursors.Default; return; }
        Cursor = CursorAt(mouse);
        if (mode != Mode.Idle)
        {
            var previous = selection;
            DragTo(mouse);
            if (mode == Mode.Draw) Invalidate(selection);
            else
            {
                // Include grips and the size label on either side of a drag.
                var dirty = Rectangle.Union(previous, selection);
                int pad = (int)Math.Ceiling(displays.Max(d => d.Scale) * 42);
                dirty.Inflate(pad * 5, pad);
                Invalidate(dirty);
            }
        }
        else if (!HasSelection)
        {
            var next = Desktop.Nearest(displays, mouse);
            if (current == next) return;
            current = next;
            Invalidate();
        }
        else if (BarVisible && bar.Track(mouse))
        {
            int pad = (int)Math.Ceiling(current.Scale * 44);
            Invalidate(new Rectangle(current.Area.Left, bar.Bounds.Top - pad,
                current.Area.Width, bar.Bounds.Height + 2 * pad));
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (mode == Mode.Idle || e.Button != MouseButtons.Left) return;
        DragTo(mouse = e.Location);
        if (mode == Mode.Draw) canvas.Commit(bar.Create(path.ToArray()));
        else if (!HasSelection) selection = initial;
        mode = Mode.Idle;
        Capture = false;
        if (HasSelection)
        {
            current = Desktop.Nearest(displays.Where(d => d.Area.IntersectsWith(selection)).DefaultIfEmpty(current).ToArray(), mouse);
            bar.Arrange(current, selection);
        }
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture || mode == Mode.Idle) return;
        // Windows Forms may release capture just after mouse-up. Recover if a
        // different application took it during a gesture.
        mode = Mode.Idle;
        selection = initial;
        Invalidate();
    }

    private void Choose(int id)
    {
        bar.Choose(id);
        bar.Arrange(current, selection);
        Cursor = CursorAt(mouse);
        Invalidate();
    }

    private void Command(int id)
    {
        CommitText();
        switch (id)
        {
            case EditBar.Undo: canvas.Undo(); break;
            case EditBar.Redo: canvas.Redo(); break;
            case EditBar.Ocr: Recognize(); return;
            case EditBar.Cancel: Close(); return;
            case EditBar.Ai:
                RefreshAi();
                if (bar.AiEnabled) OpenAi();
                return;
            case EditBar.Save or EditBar.Pin or EditBar.Done: Finish(id); return;
            default: Choose(id); return;
        }
        Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (ocrPanel != null || editor != null || !HasSelection || mode != Mode.Idle)
            return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Tab)
        {
            hidden = !hidden;
            Invalidate();
            return true;
        }
        int id = keyData switch
        {
            Keys.V => 0, Keys.P => 1, Keys.R => 2, Keys.E => 3, Keys.A => 4, Keys.T => 5, Keys.M => 6,
            Keys.Control | Keys.Z => EditBar.Undo, Keys.Control | Keys.Y => EditBar.Redo,
            Keys.Control | Keys.O => EditBar.Ocr, Keys.Control | Keys.S => EditBar.Save,
            Keys.Control | Keys.C or Keys.Enter => EditBar.Done, _ => -1
        };
        if (id < 0) return base.ProcessCmdKey(ref msg, keyData);
        Command(id);
        return true;
    }
}
