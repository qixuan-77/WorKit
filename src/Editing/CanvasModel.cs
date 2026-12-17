using System.Drawing;
using System.Drawing.Imaging;

namespace WorKit;

public enum Tool { Select, Pen, Rectangle, Ellipse, Arrow, Text, Mosaic }

public sealed record Mark(Tool Tool, Point[] Points, Color Color, int Width, int FontSize,
    int BlockSize, string Text = "");

/// <summary>
/// The original is borrowed and must outlive the model. Frame is owned by the model.
/// All marks use physical pixels relative to the frozen desktop's top-left corner.
/// </summary>
public sealed class CanvasModel : IDisposable
{
    private sealed record Change(int Index, Mark? Before, Mark? After);

    private readonly Bitmap original;
    private readonly List<Mark> marks = new();
    private readonly Stack<Change> undo = new();
    private readonly Stack<Change> redo = new();

    public Bitmap Frame { get; }
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    public CanvasModel(Bitmap original)
    {
        this.original = original;
        Frame = new Bitmap(original.Width, original.Height, PixelFormat.Format32bppRgb);
        try { Rebuild(); }
        catch { Frame.Dispose(); throw; }
    }

    private static Mark Snapshot(Mark mark) => mark with { Points = (Point[])mark.Points.Clone() };

    public void Commit(Mark mark)
    {
        if (!MarkRenderer.IsValid(mark)) return;
        Record(new Change(marks.Count, null, Snapshot(mark)));
    }

    public static Size MeasureText(Mark mark) => MarkRenderer.MeasureText(mark);

    public Mark? TextAt(Point point)
    {
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            Mark mark = marks[i];
            if (mark.Tool == Tool.Text &&
                new Rectangle(mark.Points[0], MeasureText(mark)).Contains(point))
                return Snapshot(mark);
        }
        return null;
    }

    private static bool SameMark(Mark left, Mark right) =>
        left == (right with { Points = left.Points }) && left.Points.AsSpan().SequenceEqual(right.Points);

    // Keep the original layer order. In particular, replacing text under a mosaic
    // must not cause the text to be painted above that mosaic.
    public void Replace(Mark oldMark, Mark newMark)
    {
        int index = marks.FindLastIndex(mark => SameMark(mark, oldMark));
        if (index < 0 || SameMark(oldMark, newMark)) return;
        bool delete = newMark.Tool == Tool.Text && string.IsNullOrWhiteSpace(newMark.Text);
        if (!delete && !MarkRenderer.IsValid(newMark)) return;
        Record(new Change(index, marks[index], delete ? null : Snapshot(newMark)));
    }

    private void Record(Change change)
    {
        Apply(change.Index, change.Before, change.After);
        undo.Push(change);
        redo.Clear();
    }

    public void Undo()
    {
        if (!undo.TryPeek(out Change? change)) return;
        Apply(change.Index, change.After, change.Before);
        redo.Push(undo.Pop());
    }

    public void Redo()
    {
        if (!redo.TryPeek(out Change? change)) return;
        Apply(change.Index, change.Before, change.After);
        undo.Push(redo.Pop());
    }

    private void Apply(int index, Mark? before, Mark? after)
    {
        if (before is null && after is not null && index == marks.Count)
        {
            // The frequent path is append-only. Avoid redrawing older strokes.
            MarkRenderer.Draw(Frame, after);
            marks.Add(after);
            return;
        }
        if (before is not null) marks.RemoveAt(index);
        if (after is not null) marks.Insert(index, after);
        Rebuild();
    }

    private void Rebuild()
    {
        using (Graphics graphics = Graphics.FromImage(Frame))
            graphics.DrawImageUnscaled(original, Point.Empty);
        foreach (Mark mark in marks) MarkRenderer.Draw(Frame, mark);
    }

    public void Preview(Graphics graphics, Mark mark)
    {
        if (MarkRenderer.IsValid(mark)) MarkRenderer.Preview(graphics, Frame, mark);
    }

    // PNG, clipboard, pinned windows and OCR consume the same opaque composite.
    public Bitmap Export(Rectangle selection)
    {
        if (selection.Width <= 0 || selection.Height <= 0 ||
            !new Rectangle(Point.Empty, Frame.Size).Contains(selection))
            throw new ArgumentOutOfRangeException(nameof(selection));
        return Frame.Clone(selection, PixelFormat.Format32bppRgb);
    }

    public void Dispose() => Frame.Dispose();
}
