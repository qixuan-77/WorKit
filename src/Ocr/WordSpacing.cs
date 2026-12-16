using System.Text;

namespace WorKit;

// PP-OCRv4 sometimes omits spaces in mixed-language lines. A visible gap
// needs to fall between the corresponding CTC peaks to count as a space.
internal static class WordSpacing
{
    public static string Join(List<(string Text, int Center)> tokens, ReadOnlySpan<float> bgr,
        int width, int stride, int height)
    {
        var gaps = FindGaps(bgr, width, stride, height);
        var result = new StringBuilder();
        int gap = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            while (gap < gaps.Count && gaps[gap] < token.Center)
            {
                int center = gaps[gap++];
                if (i == 0 || center <= tokens[i - 1].Center + 2 || center >= token.Center - 2) continue;
                char left = tokens[i - 1].Text[^1], right = token.Text[0];
                // Full-width Chinese punctuation can contain substantial
                // side bearings. Avoid spacing Chinese characters apart.
                bool word = char.IsAsciiLetterOrDigit(left) ||
                    (char.IsLetterOrDigit(left) && char.IsAsciiLetterOrDigit(right));
                bool punctuation = i >= 2 && char.IsAsciiLetterOrDigit(tokens[i - 2].Text[^1])
                    && ".,!?:;！？".Contains(left);
                if (char.IsLetterOrDigit(right) && (word || punctuation)) result.Append(' ');
                break;
            }
            result.Append(token.Text);
        }
        return result.ToString().Trim();
    }

    private static List<int> FindGaps(ReadOnlySpan<float> bgr, int width, int stride, int height)
    {
        // Find and then verify a majority background color. Ignore the zero
        // padding at the right of the model input and skip textured images.
        int plane = stride * height;
        int bg = 0, votes = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int p = y * stride + x;
            if (votes == 0) bg = p;
            votes += Difference(bgr, p, bg, plane) < 0.08f ? 1 : -1;
        }
        int matching = 0, start = 0;
        var gaps = new List<int>();
        for (int x = 0; x < width; x++)
        {
            bool blank = true;
            for (int y = 0; y < height; y++)
            {
                float distance = Difference(bgr, y * stride + x, bg, plane);
                if (distance < 0.08f) matching++;
                if (distance >= 0.25f) blank = false;
            }
            if (blank) continue;
            if (start > 0 && x - start >= height * 0.22) gaps.Add((start + x) / 2);
            start = x + 1;
        }
        return matching * 2 > width * height ? gaps : [];
    }

    private static float Difference(ReadOnlySpan<float> bgr, int p, int bg, int plane) =>
        Math.Max(Math.Abs(bgr[p] - bgr[bg]), Math.Max(
            Math.Abs(bgr[plane + p] - bgr[plane + bg]),
            Math.Abs(bgr[2 * plane + p] - bgr[2 * plane + bg])));
}
