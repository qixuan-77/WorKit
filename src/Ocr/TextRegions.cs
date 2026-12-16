namespace WorKit;

/// <summary>Axis-aligned DB postprocessing for horizontal desktop text.</summary>
internal static class TextRegions
{
    public static List<Rectangle> Find(ReadOnlySpan<float> map, int width, int height)
    {
        // A two-pixel dilation reconnects small gaps. Use a one-pixel border
        // so the flood fill can visit all eight neighbors without wrapping.
        int stride = width + 2;
        var mask = new bool[stride * (height + 2)];
        for (int y = 0; y < height - 1; y++)
        {
            for (int x = 0; x < width - 1; x++)
            {
                if (map[y * width + x] < 0.3f) continue;
                int p = (y + 1) * stride + x + 1;
                mask[p] = mask[p + 1] = mask[p + stride] = mask[p + stride + 1] = true;
            }
        }

        int[] neighbors = [-stride - 1, -stride, -stride + 1, -1, 1, stride - 1, stride, stride + 1];
        var boxes = new List<Rectangle>();
        var queue = new Queue<int>();
        for (int i = 0; i < mask.Length; i++)
        {
            if (!mask[i]) continue;
            queue.Enqueue(i);
            mask[i] = false;
            int left = width, right = 0, top = height, bottom = 0;
            double sum = 0;
            while (queue.TryDequeue(out int pixel))
            {
                int x = pixel % stride - 1;
                int y = pixel / stride - 1;
                left = Math.Min(left, x);
                right = Math.Max(right, x + 1);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y + 1);
                sum += map[y * width + x];
                foreach (int offset in neighbors)
                {
                    int next = pixel + offset;
                    if (!mask[next]) continue;
                    mask[next] = false;
                    queue.Enqueue(next);
                }
            }

            var box = Rectangle.FromLTRB(left, top, right, bottom);
            int area = box.Width * box.Height;
            if (box.Width < 3 || box.Height < 3 || sum / area < 0.5) continue;
            // DB predicts the inside of a text line. Expand by a distance
            // proportional to area / perimeter to restore the full glyphs.
            int expand = (int)Math.Ceiling(1.6 * area / (2 * (box.Width + box.Height)));
            box.Inflate(expand, expand);
            boxes.Add(box);
        }
        return boxes;
    }
}
