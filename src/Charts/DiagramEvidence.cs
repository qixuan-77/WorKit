using System.Text;

namespace WorKit;

// Some models describe containment as edges from a separate group of
// headings. Only normalize this when both topology and image layout agree.
internal static class DiagramEvidence
{
    public static Diagram Check(Bitmap image, Diagram diagram, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (diagram.Nodes.Any(n => n.Decision)) return diagram;
        var incoming = diagram.Edges.Select(e => e.To).ToHashSet();
        var candidates = diagram.Nodes.GroupBy(n => n.Group)
            .Where(g => g.Key != "" && g.Count() >= 2 && g.All(n => !incoming.Contains(n.Id))).ToArray();
        if (candidates.Length != 1) return diagram;
        var headers = candidates[0].ToDictionary(n => n.Id);
        var members = diagram.Nodes.Where(n => !headers.ContainsKey(n.Id)).ToArray();
        var links = diagram.Edges.Where(e => headers.ContainsKey(e.From)).ToArray();
        var business = diagram.Edges.Where(e => !headers.ContainsKey(e.From)).ToArray();
        if (business.Length == 0 || links.Length != members.Length || links.Any(e => e.Label.Length != 0) ||
            links.DistinctBy(e => e.To).Count() != members.Length ||
            links.DistinctBy(e => e.From).Count() != headers.Count ||
            diagram.Nodes.DistinctBy(n => Normalize(n.Label)).Count() != diagram.Nodes.Length)
            return diagram;

        var boxes = new Dictionary<string, Rectangle>();
        OcrEngine.Read(image, token, (box, text) =>
        {
            var key = Normalize(text);
            if (!boxes.TryAdd(key, box)) boxes[key] = Rectangle.Empty;
        });
        if (diagram.Nodes.Any(n => !boxes.TryGetValue(Normalize(n.Label), out var b) || b.IsEmpty))
            return diagram;

        var byId = diagram.Nodes.ToDictionary(n => n.Id, n => boxes[Normalize(n.Label)]);
        var parent = links.ToDictionary(e => e.To, e => e.From);
        if (business.All(e => parent[e.From] == parent[e.To])) return diagram;
        var starts = headers.Keys.Select(id => byId[id].Left).ToArray();
        if (starts.Max() - starts.Min() > Math.Max(8, image.Width / 25)) return diagram;

        foreach (string id in headers.Keys)
        {
            token.ThrowIfCancellationRequested();
            var header = byId[id];
            int y = Middle(header);
            var aligned = members.Where(n => Math.Abs(Middle(byId[n.Id]) - y) <= header.Height * 0.65).ToArray();
            if (aligned.Length != links.Count(e => e.From == id) || aligned.Any(n => parent[n.Id] != id))
                return diagram;
            int left = aligned.Min(n => byId[n.Id].Left);
            int right = aligned.Max(n => byId[n.Id].Right);
            if (left <= header.Right + 6 ||
                !ClearGap(image, header, left) ||
                !HasBorder(image, header, right, -1) || !HasBorder(image, header, right, 1))
                return diagram;
        }
        return diagram with
        {
            Nodes = members.Select(n => n with { Group = headers[parent[n.Id]].Label }).ToArray(),
            Edges = business
        };
    }

    private static string Normalize(string value) => value.Normalize(NormalizationForm.FormKC).Trim();
    private static int Middle(Rectangle r) => r.Top + r.Height / 2;
    private static int Contrast(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    // A solid arrow between the presumed heading and a member is a reason to
    // keep the original graph, even when all the text happens to align.
    private static bool ClearGap(Bitmap image, Rectangle header, int left)
    {
        int top = Math.Max(0, Middle(header) - header.Height);
        int bottom = Math.Min(image.Height, Middle(header) + header.Height);
        int step = Math.Max(1, (left - header.Right) / 24);
        for (int x = header.Right + 3; x < left - 3; x += step)
        {
            Color sample = image.GetPixel(x, top);
            int y = top + 1;
            while (y < bottom && Contrast(sample, image.GetPixel(x, y)) < 30) y++;
            if (y == bottom) return true;
        }
        return false;
    }

    // Check both horizontal frame edges across the whole row, including the
    // space between title and member boxes. Small connector crossings are OK.
    private static bool HasBorder(Bitmap image, Rectangle header, int right, int direction)
    {
        for (int distance = header.Height / 2; distance <= header.Height * 3; distance++)
        {
            int y = Middle(header) + direction * distance;
            if (y < 2 || y >= image.Height - 2) return false;
            int hits = 0;
            for (int i = 0; i < 40; i++)
            {
                int x = header.Left + (right - header.Left) * i / 40;
                if (Contrast(image.GetPixel(x, y), image.GetPixel(x, y - direction * 2)) >= 30) hits++;
            }
            if (hits >= 32) return true;
        }
        return false;
    }
}
