using System.Numerics;

namespace AuraWave.Core;

/// <summary>Picks a few strong, clearly different colors out of a small picture.</summary>
public static class CoverColors
{
    /// <param name="bgra">Four bytes per pixel: blue, green, red, alpha.</param>
    /// <returns>Null for a picture with no real color in it, such as a black and white photo.</returns>
    public static Palette? Pick(ReadOnlySpan<byte> bgra)
    {
        const int Bins = 24;
        Span<Vector3> sum = stackalloc Vector3[Bins];
        Span<float> weight = stackalloc float[Bins];
        sum.Clear();
        weight.Clear();
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            var lab = ColorMath.LinearToOklab(ColorMath.ToLinear(new(bgra[i + 2], bgra[i + 1], bgra[i])));
            float chroma = new Vector2(lab.Y, lab.Z).Length();
            if (chroma < 0.045f || lab.X < 0.15f) continue; // greys and near-blacks have no color to give
            int bin = (int)((MathF.Atan2(lab.Z, lab.Y) / MathF.Tau + 1) * Bins) % Bins;
            sum[bin] += lab * chroma;
            weight[bin] += chroma;
        }
        float all = 0;
        foreach (float w in weight) all += w;
        if (all < bgra.Length / 4 * 0.004f) return null;

        var picked = new List<(int Bin, Vector3 Lab)>();
        while (picked.Count < 5)
        {
            int best = -1;
            for (int b = 0; b < Bins; b++)
                if (weight[b] > all * 0.02f && (best < 0 || weight[b] > weight[best])
                    && picked.All(p => Math.Min((b - p.Bin + Bins) % Bins, (p.Bin - b + Bins) % Bins) > 1)) best = b;
            if (best < 0) break;
            picked.Add((best, sum[best] / weight[best]));
        }
        if (picked.Count == 0) return null;
        // Averages are duller than the picture looks, so give each color its strength back.
        var colors = picked.OrderBy(p => p.Bin).Select(p =>
        {
            var c = ColorMath.OklabToLinear(new(Math.Clamp(p.Lab.X, 0.45f, 0.8f), p.Lab.Y * 1.5f, p.Lab.Z * 1.5f));
            return ColorMath.FromLinear(c / Math.Max(c.X, Math.Max(c.Y, c.Z)));
        }).ToList();
        // One color alone would never move: add its neighbours on the color wheel.
        if (colors.Count < 3)
        {
            var one = picked[0].Lab;
            foreach (float turn in new[] { 0.7f, -0.7f })
            {
                var (s, k) = MathF.SinCos(turn);
                var c = ColorMath.OklabToLinear(new(0.6f, (one.Y * k - one.Z * s) * 1.5f, (one.Y * s + one.Z * k) * 1.5f));
                colors.Add(ColorMath.FromLinear(c / Math.Max(c.X, Math.Max(c.Y, c.Z))));
            }
        }
        return new Palette(Palette.AlbumArt, [.. colors]);
    }
}
