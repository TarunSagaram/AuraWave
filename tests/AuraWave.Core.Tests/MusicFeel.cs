using System.Numerics;
using AuraWave.Core;

namespace AuraWave.Core.Tests;

/// <summary>Puts numbers on how alive the lights look, from the frames that left the limiter.</summary>
internal sealed record MusicFeel(double Range, double Quiet, double Loud, double Neighbours, double Change, int Hues, double Vivid, double DelayMs)
{
    // The four keyboard zones and one light from each corner: the places the eye can tell apart.
    private static readonly int[] Spots = [0, 1, 2, 3, 6, 10, 11, 7];
    private static readonly (int A, int B)[] Pairs = [(0, 1), (1, 2), (2, 3), (3, 6), (3, 10), (0, 7), (0, 11), (10, 11), (6, 7)];

    public static MusicFeel Measure(IReadOnlyList<(TimeSpan Time, RgbColor[] Colors)> frames, double delayMs)
    {
        var song = frames.Where(f => f.Time.TotalSeconds > 2).ToList();
        double range = Spots.Average(s =>
        {
            var v = song.Select(f => Top(f.Colors[s])).Order().ToList();
            return v[(int)(v.Count * 0.95)] - v[(int)(v.Count * 0.05)];
        });
        double Mean(double from, double to) => song.Where(f => f.Time.TotalSeconds > from && f.Time.TotalSeconds < to).Average(f => Spots.Average(s => Top(f.Colors[s])));
        double neighbours = song.Average(f => Pairs.Average(p => Vector3.Distance(Lab(f.Colors[p.A]), Lab(f.Colors[p.B]))));
        double change = 0;
        int n = 0, second = song.FindIndex(f => f.Time >= song[0].Time + TimeSpan.FromSeconds(1));
        var hues = new double[24];
        for (int i = 0; i + second < song.Count; i++)
            foreach (int s in Spots)
            {
                Vector3 a = Lab(song[i].Colors[s]), b = Lab(song[i + second].Colors[s]);
                change += Vector2.Distance(new(a.Y, a.Z), new(b.Y, b.Z));
                n++;
                float chroma = new Vector2(a.Y, a.Z).Length();
                if (chroma > 0.05f) hues[(int)((MathF.Atan2(a.Z, a.Y) / MathF.Tau + 1) * 24) % 24]++;
            }
        double vivid = song.Average(f => Spots.Average(s => { var c = f.Colors[s]; double top = Top(c); return top < 0.08 ? 1 : 1 - Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0 / top; }));
        return new(range * 100, Mean(TestSong.Breakdown + 2, TestSong.Build) * 100, Mean(TestSong.Drop + 1, TestSong.Drop + 12) * 100,
            neighbours * 100, change / n * 100, hues.Count(h => h > n * 0.01), vivid * 100, delayMs);
    }

    public override string ToString() =>
        $"range {Range,3:N0}%  breakdown {Quiet,3:N0}% drop {Loud,3:N0}%  neighbours {Neighbours,4:N1}  color change/s {Change,4:N1}  hues {Hues,2}/24  vivid {Vivid,3:N0}%  delay {DelayMs,3:N0} ms";

    private static double Top(RgbColor c) => Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0;

    private static Vector3 Lab(RgbColor c)
    {
        static float L(byte v) { float x = v / 255f; return x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f); }
        float r = L(c.R), g = L(c.G), b = L(c.B);
        float l = MathF.Cbrt(0.4122f * r + 0.5363f * g + 0.0514f * b), m = MathF.Cbrt(0.2119f * r + 0.6807f * g + 0.1074f * b), s = MathF.Cbrt(0.0883f * r + 0.2817f * g + 0.6300f * b);
        return new(0.2105f * l + 0.7936f * m - 0.0041f * s, 1.978f * l - 2.4286f * m + 0.4506f * s, 0.0259f * l + 0.7828f * m - 0.8087f * s);
    }
}
