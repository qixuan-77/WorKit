using System.Drawing.Drawing2D;

namespace WorKit;

// A single scrollable surface keeps the number of controls independent of history size.
// A click must start and finish on the same entry and action, even after a live refresh.
internal sealed class HistoryList : Control
{
    internal enum Area { Body, Bind, Remove }
    private readonly VScrollBar _scroll = new() { TabStop = false };
    private readonly Dictionary<Guid, Bitmap> _thumbnails = [];
    private readonly Dictionary<Guid, List<int>> _bindings = [];
    private readonly bool _manage;
    private IReadOnlyList<HistoryEntry> _entries = [];
    private (HistoryEntry Entry, Area Action)? _hover, _press;
    private Font? _small;
    private float _scale = 1f;
    private int _wheel;
    public Guid? SelectedId { get; private set; }
    public event Action<HistoryEntry>? Preview;
    public event Action<HistoryEntry, Area>? Chosen;

    public HistoryList(bool manage = true)
    {
        _manage = manage;
        Text = AccessibleName = "历史记录列表";
        BackColor = Color.White;
        DoubleBuffered = ResizeRedraw = true;
        Cursor = Cursors.Hand;
        Controls.Add(_scroll);
        _scroll.ValueChanged += (_, _) => { _press = _hover = null; Invalidate(); };
    }

    private int Px(int units) => (int)Math.Round(units * _scale);
    private int RowHeight => Px(88);
    private int RowWidth => ClientSize.Width - (_entries.Count * RowHeight > Height ? _scroll.Width : 0);

    public void SetScale(float scale)
    {
        _scale = scale;
        _small?.Dispose();
        _small = new Font("Microsoft YaHei UI", Math.Max(1, Px(12)), FontStyle.Regular, GraphicsUnit.Pixel);
        ArrangeScroll();
    }

    public void RefreshEntries(HistoryStore store)
    {
        _entries = store.Entries;
        _bindings.Clear();
        for (int i = 0; i < 10; i++)
        {
            if (store.Slot(i) is not { } entry) continue;
            if (!_bindings.TryGetValue(entry.Id, out var digits)) _bindings[entry.Id] = digits = [];
            digits.Add(i);
        }
        _press = _hover = null;
        ArrangeScroll();
        if (SelectedId == null || !_entries.Any(e => e.Id == SelectedId))
            SelectedId = _entries.FirstOrDefault()?.Id;
        foreach (var id in _thumbnails.Keys.ToArray())
            if (!_entries.Any(e => e.Id == id)) Evict(id);
        Invalidate();
    }

    private void ArrangeScroll()
    {
        int height = RowHeight * _entries.Count;
        _scroll.Bounds = new Rectangle(Width - Px(17), 0, Px(17), Height);
        _scroll.Maximum = Math.Max(height - 1, 0);
        _scroll.LargeChange = Math.Max(1, Height);
        _scroll.SmallChange = Math.Max(1, RowHeight / 2);
        _scroll.Value = Math.Min(_scroll.Value, Math.Max(0, height - Height));
        _scroll.Visible = height > Height;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ArrangeScroll();
    }

    private Rectangle Command(Area action, int y) =>
        new(RowWidth - Px(action == Area.Bind ? 98 : 52), y + Px(48), Px(42), Px(28));

    private (HistoryEntry Entry, Area Action)? Hit(Point p)
    {
        if (!ClientRectangle.Contains(p) || p.X >= RowWidth) return null;
        int index = (p.Y + _scroll.Value) / RowHeight;
        if (index >= _entries.Count) return null;
        int top = index * RowHeight - _scroll.Value;
        if (_manage && p.X >= RowWidth - Px(104) && p.Y >= top + Px(42))
        {
            if (Command(Area.Bind, top).Contains(p)) return (_entries[index], Area.Bind);
            if (Command(Area.Remove, top).Contains(p)) return (_entries[index], Area.Remove);
            return null; // A miss in the command strip must never paste.
        }
        return (_entries[index], Area.Body);
    }

    private void SelectEntry(HistoryEntry entry)
    {
        if (entry.Id == SelectedId) return;
        SelectedId = entry.Id;
        Invalidate();
        Preview?.Invoke(entry);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = Hit(e.Location);
        if (hit == _hover) return;
        _hover = hit;
        Invalidate();
        if (hit.HasValue) SelectEntry(hit.Value.Entry);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _press = Hit(e.Location);
        Focus();
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var hit = Hit(e.Location);
        bool fire = e.Button == MouseButtons.Left && hit == _press;
        _press = null;
        Invalidate();
        if (fire && hit.HasValue) Chosen?.Invoke(hit.Value.Entry, hit.Value.Action);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _wheel += e.Delta;
        int steps = _wheel / SystemInformation.MouseWheelScrollDelta;
        _wheel %= SystemInformation.MouseWheelScrollDelta;
        _scroll.Value = Math.Clamp(_scroll.Value - steps * RowHeight, 0, Math.Max(0, _entries.Count * RowHeight - Height));
        if (Hit(e.Location) is { } hit) SelectEntry(hit.Entry);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_entries.Count == 0 || e.KeyData is not (Keys.Up or Keys.Down or Keys.Enter)) return;
        e.SuppressKeyPress = true;
        int index = 0;
        while (index < _entries.Count - 1 && _entries[index].Id != SelectedId) index++;
        if (e.KeyData == Keys.Enter) { Chosen?.Invoke(_entries[index], Area.Body); return; }
        index = Math.Clamp(index + (e.KeyData == Keys.Up ? -1 : 1), 0, _entries.Count - 1);
        int y = index * RowHeight;
        if (y < _scroll.Value) _scroll.Value = y;
        else if (y + RowHeight > _scroll.Value + Height) _scroll.Value = y + RowHeight - Height;
        SelectEntry(_entries[index]);
    }

    private void Evict(Guid id)
    {
        _thumbnails[id].Dispose();
        _thumbnails.Remove(id);
    }

    private Bitmap? Thumbnail(HistoryEntry item)
    {
        if (_thumbnails.TryGetValue(item.Id, out var cached)) return cached;
        if (Theme.Thumbnail(item) is not { } image) return null;
        if (_thumbnails.Count >= Math.Max(24, Height / RowHeight + 2)) Evict(_thumbnails.Keys.First());
        return _thumbnails[item.Id] = image;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_entries.Count == 0)
            TextRenderer.DrawText(g, "暂无历史记录", Font, ClientRectangle, Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        for (int i = _scroll.Value / RowHeight; i < _entries.Count; i++)
        {
            int top = i * RowHeight - _scroll.Value;
            if (top >= Height) break;
            PaintRow(g, _entries[i], top);
        }
    }

    private void PaintRow(Graphics g, HistoryEntry item, int top)
    {
        var small = _small ?? Font;
        int width = RowWidth;
        bool selected = item.Id == SelectedId;
        bool pressed = _press?.Entry.Id == item.Id && _press == _hover;
        const TextFormatFlags single = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        Rectangle Box(int x, int y, int w, int h) => new(Px(x), top + Px(y), Px(w), Px(h));
        if (selected)
        {
            var color = pressed && _press?.Action == Area.Body ? Color.FromArgb(194, 236, 226) : Theme.Mint;
            using var fill = new SolidBrush(color);
            g.FillRectangle(fill, 0, top, width, RowHeight);
            Theme.Round(g, Box(0, 9, 4, 70), Px(2), Theme.Accent);
        }
        using var line = new Pen(Theme.Line);
        g.DrawLine(line, Px(16), top + RowHeight - 1, width - Px(12), top + RowHeight - 1);
        Rectangle icon = Box(15, 14, 42, 42);
        Theme.Round(g, icon, Px(7), selected ? Color.White : Theme.Surface);
        if (item.IsImage && Thumbnail(item) is { } image)
        {
            double ratio = Math.Min((double)icon.Width / image.Width, (double)icon.Height / image.Height);
            int w = Math.Max(1, (int)(image.Width * ratio)), h = Math.Max(1, (int)(image.Height * ratio));
            g.DrawImage(image, icon.X + (icon.Width - w) / 2, icon.Y + (icon.Height - h) / 2, w, h);
        }
        else Theme.Icon(g, item.IsImage ? Symbol.Image : Symbol.Text,
            new Point(Px(36), top + Px(35)), _scale, Theme.Accent);
        var timestamp = item.CopiedAt.LocalDateTime;
        string time = timestamp.ToString(timestamp.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm");
        TextRenderer.DrawText(g, item.IsImage ? "图片" : "文字", small, Box(14, 56, 44, 20),
            selected ? Theme.Accent : Theme.Muted, single | TextFormatFlags.HorizontalCenter);
        var summary = Rectangle.FromLTRB(Px(70), top + Px(14), width - Px(13), top + Px(46));
        TextRenderer.DrawText(g, Theme.Summary(item), Font, summary, Theme.Ink, single);
        var dateBox = Rectangle.FromLTRB(Px(70), top + Px(49), width - Px(_manage ? 102 : 5), top + Px(75));
        TextRenderer.DrawText(g, time, small, dateBox, Theme.Muted, single);
        if (_bindings.TryGetValue(item.Id, out var digits))
        {
            int x = dateBox.X + TextRenderer.MeasureText(g, time, small).Width + Px(8);
            string keys = "Alt+" + string.Join("/", digits);
            int available = dateBox.Right - x;
            var badge = new Rectangle(x, top + Px(51),
                Math.Min(available, TextRenderer.MeasureText(g, keys, small).Width + Px(10)), Px(22));
            if (badge.Width >= Px(34))
            {
                Theme.Round(g, badge, Px(5), selected ? Color.White : Theme.Mint);
                TextRenderer.DrawText(g, keys, small, badge, Theme.Accent, single | TextFormatFlags.HorizontalCenter);
            }
        }
        if (!_manage) return;
        foreach (var area in new[] { Area.Bind, Area.Remove })
        {
            var bounds = Command(area, top);
            bool active = _hover == (item, area);
            bool remove = area == Area.Remove;
            if (active)
                Theme.Round(g, bounds, Px(5), pressed ? Theme.Line : remove ? Theme.Rose : Color.White);
            var ink = remove ? active ? Theme.Warning : Theme.Muted : Theme.Accent;
            TextRenderer.DrawText(g, remove ? "删除" : "绑定", small, bounds, ink, single | TextFormatFlags.HorizontalCenter);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _small?.Dispose();
            foreach (var image in _thumbnails.Values) image.Dispose();
            _thumbnails.Clear();
        }
        base.Dispose(disposing);
    }
}
