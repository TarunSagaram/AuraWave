using System.Numerics;

namespace AuraWave.Core;

public enum TypingStyle { Off, Ripple, Sparks, HeatTrail }

/// <summary>
/// Light that follows typing, laid over whatever is playing. It is told only where a key is, not what was typed;
/// it remembers the last few places for a few seconds, in memory, and forgets them all when switched off.
/// </summary>
public sealed class TypingEffect
{
    private const int MaxPresses = 16;
    private const double RippleTime = 1.1, SparkTime = 0.9;
    /// <summary>Seconds until a warm key has mostly cooled down.</summary>
    private const float Cooling = 4;

    private readonly record struct Press(Vector2 At, double Time, int Number);

    private readonly List<Press> _presses = [];
    private double _time;
    private int _number;

    public TypingStyle Style
    {
        get;
        set
        {
            field = value;
            _presses.Clear();
            Version++;
        }
    }

    /// <summary>Goes up when everything was forgotten, so the devices forget too.</summary>
    internal int Version { get; private set; }
    /// <summary>How many places are remembered now.</summary>
    public int Remembered => _presses.Count;

    /// <param name="at">Metres, on the same picture as the lights.</param>
    public void Add(Vector2 at)
    {
        if (Style == TypingStyle.Off) return;
        if (_presses.Count == MaxPresses) _presses.RemoveAt(0);
        _presses.Add(new(at, _time, _number++));
    }

    internal void Step(double seconds)
    {
        _time += seconds;
        _presses.RemoveAll(p => _time - p.Time > RippleTime);
    }

    /// <summary>Lays the effect over one device's colors.</summary>
    /// <param name="heat">The warmth of each of its lights, kept by the caller.</param>
    internal void Render(ReadOnlySpan<Vector2> places, bool keys, float[] heat, double seconds, Span<RgbColor> colors)
    {
        if (Style == TypingStyle.Off) return;
        float cool = MathF.Exp(-(float)seconds / Cooling * 1.6f);
        for (int i = 0; i < colors.Length; i++)
        {
            float level = 0;
            var light = Vector3.One;
            if (Style == TypingStyle.HeatTrail)
            {
                foreach (var p in _presses)
                    if (_time - p.Time < 0.15) heat[i] = Math.Min(1, heat[i] + (float)seconds / 0.15f * 0.55f * Near(places[i], p.At, keys ? 0.013f : 0.04f));
                heat[i] *= cool;
                // Violet when warm, then red, orange and nearly white.
                float h = heat[i];
                light = h < 0.35f ? Vector3.Lerp(new(0.25f, 0, 0.5f), new(1, 0.02f, 0.02f), h / 0.35f)
                    : h < 0.75f ? Vector3.Lerp(new(1, 0.02f, 0.02f), new(1, 0.3f, 0), (h - 0.35f) / 0.4f) : Vector3.Lerp(new(1, 0.3f, 0), new(1, 0.75f, 0.35f), (h - 0.75f) / 0.25f);
                level = Math.Clamp(h * 3, 0, 1);
            }
            else
                foreach (var p in _presses)
                {
                    float age = (float)(_time - p.Time), distance = Vector2.Distance(places[i], p.At), now;
                    if (Style == TypingStyle.Ripple)
                    {
                        float ring = (distance - age * 0.42f) / 0.026f;
                        now = MathF.Exp(-ring * ring) * (1 - age / (float)RippleTime);
                    }
                    else
                    {
                        // The key itself, and a handful of keys close by that catch fire a moment later.
                        if (age > SparkTime) continue;
                        float luck = Hash(p.Number, i), start = distance < 0.008f ? 0 : 0.04f + 0.25f * luck;
                        bool lit = distance < 0.008f || distance < 0.075f && luck < 0.28f;
                        now = lit && age >= start ? 1 - (age - start) / ((float)SparkTime - start) : 0;
                    }
                    if (now <= level) continue;
                    level = now;
                    if (Style == TypingStyle.Sparks) light = Palette.Find("Rainbow").Sample(p.Number * 0.382f);
                }
            if (level <= 0.003f) continue;
            var under = ColorMath.ToLinear(colors[i]);
            colors[i] = ColorMath.FromLinear(Vector3.Lerp(under, light, level), 1);
        }
    }

    private static float Near(Vector2 a, Vector2 b, float reach) => MathF.Exp(-Vector2.DistanceSquared(a, b) / (reach * reach));

    private static float Hash(int a, int b)
    {
        uint h = unchecked((uint)a * 374761393u + (uint)b * 668265263u);
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return (h ^ (h >> 16)) / (float)uint.MaxValue;
    }
}
