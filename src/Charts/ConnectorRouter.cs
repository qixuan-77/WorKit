namespace WorKit;

/// <summary>Orthogonal paths avoid nodes and labels, with costs for bends, crossings and sharing a run.</summary>
internal sealed class ConnectorRouter(int width, int height, CancellationToken token)
{
    private readonly byte[,] _cells = new byte[width, height];
    private const byte Solid = 4;
    private static readonly Size[] Directions = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];
    private readonly record struct Visit(Point Point, int Direction);
    private const string TooDense = "图中连线过于密集，无法清晰绘制，请分区截图。";

    public void Block(Rectangle area)
    {
        for (int y = area.Y; y <= area.Bottom; y++)
            for (int x = area.X; x <= area.Right; x++)
                _cells[x, y] = Solid;
    }

    private bool Inside(Point p) => p.X > 1 && p.X < width - 2 && p.Y > 8 && p.Y < height - 2;

    private static Point Port(Rectangle r, int side) =>
        new(r.Left + r.Width / 2 + Directions[side].Width * (r.Width / 2),
            r.Top + r.Height / 2 + Directions[side].Height * (r.Height / 2));

    public Point[] Route(Rectangle source, Rectangle target)
    {
        var frontier = new PriorityQueue<Visit, int>();
        var cost = new Dictionary<Visit, int>();
        var parent = new Dictionary<Visit, Visit>();
        var finished = new HashSet<Visit>();

        void Offer(Visit step, int score, Visit? prior)
        {
            var p = step.Point;
            if (!Inside(p) || _cells[p.X, p.Y] == Solid) return;
            byte trace = _cells[p.X, p.Y];
            if (trace != 0) score += (trace & (1 << (step.Direction % 2))) != 0 ? 32 : 8;
            if (cost.TryGetValue(step, out int old) && score >= old) return;
            cost[step] = score;
            if (prior.HasValue) parent[step] = prior.Value;
            int lowerBound = Math.Max(0, Math.Max(target.Left - p.X, p.X - target.Right))
                + Math.Max(0, Math.Max(target.Top - p.Y, p.Y - target.Bottom));
            frontier.Enqueue(step, score + lowerBound);
        }

        for (int side = 0; side < 4; side++)
        {
            if (source == target && side != 0) continue;
            Offer(new(Port(source, side) + Directions[side], side), 0, null);
        }
        while (frontier.TryDequeue(out var current, out _))
        {
            token.ThrowIfCancellationRequested();
            if (!finished.Add(current)) continue;
            int entrySide = (current.Direction + 2) % 4;
            var destination = Port(target, entrySide);
            if (current.Point + Directions[current.Direction] == destination && (source != target || entrySide != 0))
            {
                List<Point> points = [destination];
                var tail = current;
                while (true)
                {
                    points.Add(tail.Point);
                    if (!parent.TryGetValue(tail, out var prev)) break;
                    tail = prev;
                }
                points.Add(Port(source, tail.Direction));
                points.Reverse();
                for (int i = 1; i < points.Count - 1; i++)
                {
                    Point p = points[i];
                    if (points[i - 1].X != points[i + 1].X) _cells[p.X, p.Y] |= 1;
                    if (points[i - 1].Y != points[i + 1].Y) _cells[p.X, p.Y] |= 2;
                }
                return points.ToArray();
            }
            for (int side = 0; side < 4; side++)
            {
                if (side == entrySide) continue;
                Offer(new(current.Point + Directions[side], side), cost[current] + (current.Direction == side ? 1 : 7), current);
            }
        }
        throw new InvalidDataException(TooDense);
    }

    public Rectangle Caption(Point[] path, int w, int h)
    {
        bool Free(Rectangle box)
        {
            if (!Inside(box.Location) || !Inside(new Point(box.Right, box.Bottom))) return false;
            for (int y = box.Top; y <= box.Bottom; y++)
                for (int x = box.Left; x <= box.Right; x++)
                    if (_cells[x, y] != 0) return false;
            return true;
        }
        foreach (var index in Enumerable.Range(1, path.Length - 2).OrderBy(i => Math.Abs(i - path.Length / 2)))
        {
            var p = path[index];
            Rectangle[] candidates = [
                new(p.X + 1, p.Y - h / 2, w, h), new(p.X - w - 1, p.Y - h / 2, w, h),
                new(p.X - w / 2, p.Y - h - 1, w, h), new(p.X - w / 2, p.Y + 1, w, h)];
            foreach (var box in candidates)
            {
                if (!Free(box)) continue;
                Block(box);
                return box;
            }
        }
        throw new InvalidDataException(TooDense);
    }
}
