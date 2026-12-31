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
    private readonly int[] _layerLamp; // the lamp number that layers know this lamp by
    private readonly float[][] _neighbours;
    private readonly string?[] _key;

    /// <param name="surface">The part of a larger picture these lamps show. Without it they show all of it.</param>
    public EffectEngine(IReadOnlyList<LampInfo> lamps, Surface? surface = null)
    {
        float width = Math.Max(lamps.Max(l => l.Position.X), 0.001f);
        float depth = Math.Max(lamps.Max(l => l.Position.Y), 0.001f);
        _position = lamps.Select(l => surface is null ? new Vector2(l.Position.X / width, l.Position.Y / depth)
            : (surface.Offset + new Vector2(l.Position.X, l.Position.Y)) / surface.Size).ToArray();
        _key = lamps.Select(l => l.Key).ToArray();
        _isKeyboard = lamps.Select(l => l.Purposes.Contains("Control")).ToArray();
        _layerLamp = lamps.Select(l => l.Follows ?? l.Index).ToArray();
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
        var shared = Palette.Find(profile.Palette, profile.PaletteColors);
        Span<Vector3> mixed = stackalloc Vector3[LampCount], light = stackalloc Vector3[LampCount];
        Span<float> cover = stackalloc float[LampCount];
        mixed.Clear();
        foreach (var layer in profile.Layers)
        {
            if (layer.Hidden) continue;
            var palette = layer.Colors is null ? shared : Palette.Find(null, layer.Colors);
            bool dims = layer.Blend == BlendMode.Multiply;
            float brightness = MathF.Pow(layer.Brightness, 2.2f);
            for (int i = 0; i < LampCount; i++)
            {
                (light[i], cover[i]) = (Vector3.Zero, 0);
                if (!layer.Covers(_layerLamp[i], _isKeyboard[i])) continue;
                var (hue, level) = Evaluate(layer, _position[i], phase);
                cover[i] = (dims ? 1 - level : level) * layer.Opacity;
                if (!dims) light[i] = palette.Sample(hue) * (brightness * cover[i]);
            }
            for (int i = 0; i < LampCount; i++)
            {
                var (l, c) = (light[i], cover[i]);
                if (layer.Softness > 0)
                {
                    var (spillLight, spillCover) = (Vector3.Zero, 0f);
                    for (int j = 0; j < LampCount; j++)
                    {
                        spillLight += light[j] * _neighbours[i][j];
                        spillCover += cover[j] * _neighbours[i][j];
                    }
                    (l, c) = (Vector3.Lerp(l, spillLight, layer.Softness), float.Lerp(c, spillCover, layer.Softness));
                }
                mixed[i] = layer.Blend == BlendMode.Add ? Vector3.Min(mixed[i] + l, Vector3.One) : mixed[i] * (1 - c) + l;
            }
        }
        for (int i = 0; i < LampCount; i++)
        {
            // A painted key keeps exactly its color, whatever plays around it.
            if (_key[i] is { } key && profile.KeyColors?.TryGetValue(key, out var painted) == true)
            {
                output[i] = ColorMath.FromLinear(ColorMath.ToLinear(painted), profile.Brightness);
                continue;
            }
            var soft = Vector3.Zero;
            for (int j = 0; j < LampCount; j++) soft += mixed[j] * _neighbours[i][j];
            output[i] = ColorMath.FromLinear(Vector3.Lerp(mixed[i], soft, profile.Softness), profile.Brightness);
        }
    }

    /// <summary>Where on the palette a layer is at one light, and how strongly it shows there.</summary>
    private static (float Hue, float Level) Evaluate(Layer layer, Vector2 at, double phase)
    {
        var (sin, cos) = MathF.SinCos(layer.Angle * MathF.PI / 180);
        float along = (at.X - 0.5f) * cos + (at.Y - 0.5f) * sin + 0.5f;
        double time = phase * layer.Speed;
        float wrapped = (float)(time - Math.Floor(time));

        float level = 1; // brightness of this layer, 0 to 1
        float hue = layer.Offset; // place on the palette
        // Effects that don't move through the colors themselves spread a layer's own colors across it, first to last.
        if (layer.Colors is { Count: > 1 } own
            && layer.Effect is (EffectKind.Solid or EffectKind.Wave or EffectKind.Breathe or EffectKind.Flicker or EffectKind.Ripple))
            hue += Math.Clamp(along, 0, 1) * (own.Count - 1) / own.Count;
        switch (layer.Effect)
        {
            case EffectKind.Solid: break;
            case EffectKind.Gradient: hue += along * layer.Scale; break;
            case EffectKind.Flow: hue += along * layer.Scale - wrapped; break;
            case EffectKind.Noise: hue += Noise(at * layer.Scale, time) * 1.4f; break;
            case EffectKind.Wave: level = Dip(layer.Depth, MathF.Cos(MathF.Tau * (along * layer.Scale - wrapped))); break;
            case EffectKind.Ripple:
                float distance = (at - new Vector2(0.5f)).Length() / 0.71f;
                level = Dip(layer.Depth, MathF.Cos(MathF.Tau * (distance * layer.Scale - wrapped)));
                break;
            case EffectKind.Cycle: hue += wrapped; break;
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

        return (hue, level);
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
