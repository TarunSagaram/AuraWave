using System.Numerics;

namespace AuraWave.Core;

/// <summary>
/// Works out one color per lamp for a profile at a moment in time. The same inputs always give the same
/// colors, so previews and tests match the lights. The result is a request: it still goes through the limiter.
/// </summary>
public sealed class EffectEngine
{
    private readonly Vector2[] _position; // 0 to 1, left to right and back to front
    private readonly bool[] _isKeyboard;
    private readonly float[][] _neighbours;

    public EffectEngine(IReadOnlyList<LampInfo> lamps)
    {
        float width = Math.Max(lamps.Max(l => l.Position.X), 0.001f);
        float depth = Math.Max(lamps.Max(l => l.Position.Y), 0.001f);
        _position = lamps.Select(l => new Vector2(l.Position.X / width, l.Position.Y / depth)).ToArray();
        _isKeyboard = lamps.Select(l => l.Purposes.Contains("Control")).ToArray();
        _neighbours = _position.Select(a =>
        {
            var weights = _position.Select(b => MathF.Exp(-Vector2.DistanceSquared(a, b) / 0.12f)).ToArray();
            float sum = weights.Sum();
            return weights.Select(w => w / sum).ToArray();
        }).ToArray();
    }

    public int LampCount => _position.Length;

    /// <param name="phase">Seconds of effect time, already multiplied by the profile's speed.</param>
    public void Render(Profile profile, double phase, Span<RgbColor> output)
    {
        var palette = Palette.Find(profile.Palette);
        Span<Vector3> mixed = stackalloc Vector3[LampCount];
        for (int i = 0; i < LampCount; i++)
        {
            var color = Vector3.Zero;
            foreach (var layer in profile.Layers)
            {
                if (layer.Region == LampRegion.Keyboard && !_isKeyboard[i] || layer.Region == LampRegion.Edge && _isKeyboard[i]) continue;
                color = Blend(color, layer, _position[i], phase, palette);
            }
            mixed[i] = color;
        }
        for (int i = 0; i < LampCount; i++)
        {
            var soft = Vector3.Zero;
            for (int j = 0; j < LampCount; j++) soft += mixed[j] * _neighbours[i][j];
            output[i] = ColorMath.FromLinear(Vector3.Lerp(mixed[i], soft, profile.Softness), profile.Brightness);
        }
    }

    private static Vector3 Blend(Vector3 below, Layer layer, Vector2 at, double phase, Palette palette)
    {
        var (sin, cos) = MathF.SinCos(layer.Angle * MathF.PI / 180);
        float along = (at.X - 0.5f) * cos + (at.Y - 0.5f) * sin + 0.5f;
        double time = phase * layer.Speed;
        float wrapped = (float)(time - Math.Floor(time));

        float level = 1; // brightness of this layer, 0 to 1
        float hue = layer.Offset; // place on the palette
        switch (layer.Effect)
        {
            case EffectKind.Solid: break;
            case EffectKind.Gradient: hue += along * layer.Scale; break;
            case EffectKind.Flow: hue += along * layer.Scale - wrapped; break;
            case EffectKind.Noise: hue += Noise(at * layer.Scale, time) * 1.4f; break;
            case EffectKind.Wave: level = Dip(layer.Depth, MathF.Cos(MathF.Tau * (along * layer.Scale - wrapped))); break;
            case EffectKind.Breathe: level = Dip(layer.Depth, MathF.Cos(MathF.Tau * wrapped)); break;
            case EffectKind.Flicker: level = 1 - layer.Depth * Noise(at * layer.Scale + new Vector2(17, 5), time); break;
            case EffectKind.Comet:
                // Runs off one side fully before it comes back on the other.
                const float lead = 0.6f, tail = 0.9f;
                float behind = -lead + wrapped * (1 + lead + tail) - along;
                float size = Math.Max(layer.Scale, 0.2f);
                level = behind < 0 ? MathF.Exp(-behind * behind / (0.06f * size)) : MathF.Exp(-behind * behind / (0.12f * size));
                hue += along * 0.5f;
                break;
        }

        if (layer.Blend == BlendMode.Multiply) return below * (1 + (level - 1) * layer.Opacity);
        var color = palette.Sample(hue);
        return layer.Blend == BlendMode.Add
            ? Vector3.Min(below + color * (level * layer.Opacity), Vector3.One)
            : Vector3.Lerp(below, color, level * layer.Opacity);
    }

    private static float Dip(float depth, float cosine) => 1 - depth * (0.5f - 0.5f * cosine);

    /// <summary>Smooth random values between 0 and 1 that drift over space and time.</summary>
    private static float Noise(Vector2 at, double time)
    {
        long t0 = (long)Math.Floor(time);
        int x0 = (int)MathF.Floor(at.X), y0 = (int)MathF.Floor(at.Y);
        float x = Smooth(at.X - x0), y = Smooth(at.Y - y0), t = Smooth((float)(time - t0));
        return float.Lerp(Plane(t0), Plane(t0 + 1), t);

        float Plane(long z) => float.Lerp(
            float.Lerp(Hash(x0, y0, z), Hash(x0 + 1, y0, z), x),
            float.Lerp(Hash(x0, y0 + 1, z), Hash(x0 + 1, y0 + 1, z), x), y);
    }

    private static float Smooth(float v) => v * v * (3 - 2 * v);

    private static float Hash(int x, int y, long z)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h = (h ^ (h >> 16)) * 2654435769u;
            return (h ^ (h >> 15)) / (float)uint.MaxValue;
        }
    }
}
