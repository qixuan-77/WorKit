using System.Drawing;
using System.Drawing.Imaging;

namespace WorKit;

internal static class EditingTests
{
    public static void Run()
    {
        CheckGeometry();
        CheckToolsAndHistory();
        CheckMosaicAndTextOrder();
        CheckCrossScreenCrop();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void CheckGeometry()
    {
        var desktop = Rectangle.FromLTRB(-1920, -1440, 2560, 1080);
        var start = new Point(-45, -960);
        var end = new Point(800, 300);
        var area = Geometry.Between(start, end);
        Require(area == new Rectangle(-45, -960, 845, 1260), "Negative desktop origin");
        Require(Geometry.Between(end, start) == area, "Reverse drag");
        Require(Geometry.Clamp(new Point(-2200, 2000), desktop) == new Point(-1920, 1080),
            "Clamp at desktop edge");
        Require(Geometry.Move(area, new Point(5000, 5000), desktop) ==
            new Rectangle(1715, -180, 845, 1260), "Move to lower-right edge");
        Require(Geometry.Move(area, new Point(-5000, -5000), desktop).Location ==
            desktop.Location, "Move to upper-left edge");
        Require(Geometry.Move(desktop, new Point(100, 20), desktop) == desktop, "Full screen");
    }

    private static Mark Stroke(Tool tool, params Point[] points) =>
        new(tool, points, Color.Crimson, 5, 22, 10);

    private static Bitmap White(int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);
        return bitmap;
    }

    private static void SamePixels(Bitmap expected, Bitmap actual, string message)
    {
        Require(expected.Size == actual.Size, message);
        for (int y = 0; y < actual.Height; y++)
            for (int x = 0; x < actual.Width; x++)
                if (actual.GetPixel(x, y).ToArgb() != expected.GetPixel(x, y).ToArgb())
                    throw new InvalidOperationException($"{message} at ({x}, {y})");
    }

    private static bool HasInk(Bitmap image, Rectangle area)
    {
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (image.GetPixel(x, y).ToArgb() != Color.White.ToArgb()) return true;
        return false;
    }

    private static void CheckToolsAndHistory()
    {
        using var source = White(320, 160);
        using var model = new CanvasModel(source);
        Rectangle full = new(Point.Empty, source.Size);
        model.Commit(Stroke(Tool.Rectangle, new Point(1, 1), new Point(1, 30)));
        model.Commit(Stroke(Tool.Text, new Point(5, 5)));
        Require(!model.CanUndo && !model.CanRedo, "Ignore degenerate marks");

        var pen = Stroke(Tool.Pen, new(10, 10), new(45, 32), new(15, 50));
        model.Commit(pen);
        pen.Points[1] = new Point(280, 40); // The recorder must own its points.
        model.Commit(Stroke(Tool.Rectangle, new(130, 52), new(80, 10)));
        model.Commit(Stroke(Tool.Ellipse, new(155, 10), new(208, 52)));
        model.Commit(Stroke(Tool.Arrow, new(302, 52), new(240, 10)));
        var label = Stroke(Tool.Text, new Point(10, 80)) with { Text = "文档 123 ABC\r\n第二行" };
        model.Commit(label);
        Require(HasInk(model.Frame, new Rectangle(6, 5, 48, 52)), "Pen");
        Require(HasInk(model.Frame, new Rectangle(76, 5, 60, 52)), "Rectangle");
        Require(HasInk(model.Frame, new Rectangle(151, 5, 62, 52)), "Ellipse");
        Require(HasInk(model.Frame, new Rectangle(235, 5, 72, 52)), "Arrow");
        Require(HasInk(model.Frame, new Rectangle(10, 80, 180, 65)), "Text");
        Require(CanvasModel.MeasureText(label).Height > 2 * label.FontSize, "Multiline font");
        Require(model.TextAt(new Point(12, 82))?.Text == label.Text, "Text hit");
        Require(model.TextAt(new Point(315, 120)) is null, "Text miss");

        using var before = model.Export(full);
        var mosaic = Stroke(Tool.Mosaic, new(55, 55), new(5, 5));
        using var preview = model.Export(full);
        using (var graphics = Graphics.FromImage(preview)) model.Preview(graphics, mosaic);
        SamePixels(before, model.Frame, "Preview mutated the frame");
        model.Commit(mosaic);
        SamePixels(preview, model.Frame, "Preview differs from committed mosaic");
        for (int i = 0; i < 6; i++) model.Undo();
        Require(!model.CanUndo && model.CanRedo, "Undo history");
        SamePixels(source, model.Frame, "Undo to original");
        for (int i = 0; i < 6; i++) model.Redo();
        SamePixels(preview, model.Frame, "Replay all tool types");
        model.Undo();
        SamePixels(before, model.Frame, "Undo mosaic");
        model.Commit(Stroke(Tool.Pen, new Point(300, 100)));
        Require(!model.CanRedo && HasInk(model.Frame, new Rectangle(298, 98, 4, 4)), "New branch");
        Require(!HasInk(source, full), "Original was modified");
    }

    private static void CheckMosaicAndTextOrder()
    {
        using var source = White(140, 60);
        source.SetPixel(2, 2, Color.Black);
        using var model = new CanvasModel(source);
        var label = Stroke(Tool.Text, new Point(8, 3)) with { Text = "ABC" };
        model.Commit(label);
        var area = new Rectangle(2, 2, 121, 47);
        model.Commit(Stroke(Tool.Mosaic, area.Location, new(area.Right, area.Bottom))
            with { BlockSize = 128 });
        using var covered = model.Export(area);
        Color averaged = covered.GetPixel(0, 0);
        Require(averaged.G is > 0 and < 254 && averaged.A == 255, "Actual composite average");
        Require(model.Frame.GetPixel(1, 2).ToArgb() == Color.White.ToArgb(), "Mosaic overflow");
        Mark hit = model.TextAt(new Point(10, 4)) ?? throw new InvalidOperationException("Edit text");
        var edited = hit with { Text = "中文 ABC" };
        model.Replace(hit, edited);
        using var after = model.Export(area);
        Require(after.GetPixel(0, 0).G < averaged.G, "Text changed under mosaic");
        for (int y = 0; y < after.Height; y++)
            for (int x = 0; x < after.Width; x++)
                Require(after.GetPixel(x, y) == after.GetPixel(0, 0), "Mosaic layer order");
        model.Undo();
        using var restored = model.Export(area);
        SamePixels(covered, restored, "Undo text replacement");
        model.Redo();
        model.Replace(edited, edited with { Text = "" });
        Require(model.TextAt(new Point(10, 4)) == null, "Delete text");
        model.Undo();
        using var undeleted = model.Export(area);
        SamePixels(after, undeleted, "Undo text deletion");
    }

    private static void CheckCrossScreenCrop()
    {
        using var source = White(100, 160);
        using (var graphics = Graphics.FromImage(source))
        {
            graphics.FillRectangle(Brushes.Navy, 0, 0, 100, 80);
            graphics.FillRectangle(Brushes.Gold, 0, 80, 100, 80);
        }
        using var model = new CanvasModel(source);
        model.Commit(Stroke(Tool.Pen, new(50, 40), new(50, 120)));
        var area = Geometry.Between(new Point(97, 145), new Point(8, 15));
        using var first = model.Export(area);
        Require(first.Size == new Size(89, 130), "Cross-screen dimensions");
        Require(first.GetPixel(0, 64).ToArgb() == Color.Navy.ToArgb() &&
            first.GetPixel(0, 65).ToArgb() == Color.Gold.ToArgb(), "Seam pixels");
        var moved = Geometry.Move(area, new Point(2, 15), new Rectangle(Point.Empty, source.Size));
        using var second = model.Export(moved);
        Require(first.GetPixel(42, 65).ToArgb() == Color.Crimson.ToArgb() &&
            second.GetPixel(40, 50).ToArgb() == Color.Crimson.ToArgb(), "Mark moved with crop");
        using var last = model.Export(new Rectangle(99, 159, 1, 1));
        Require(last.GetPixel(0, 0).ToArgb() == Color.Gold.ToArgb(), "Last desktop pixel");
    }
}
