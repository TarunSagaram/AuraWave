using System.Numerics;

namespace AuraWave.Core;

/// <summary>Colors are mixed in linear light, and palettes blend in OKLab so midpoints stay clean instead of going grey.</summary>
internal static class ColorMath
{
    private static readonly float[] ToLinearTable = Enumerable.Range(0, 256).Select(i =>
    {
        float v = i / 255f;
        return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    }).ToArray();

    public static Vector3 ToLinear(RgbColor c) => new(ToLinearTable[c.R], ToLinearTable[c.G], ToLinearTable[c.B]);

    public static RgbColor FromLinear(Vector3 c, float brightness = 1) =>
        new(ToByte(c.X, brightness), ToByte(c.Y, brightness), ToByte(c.Z, brightness));

    private static byte ToByte(float v, float brightness)
    {
        v = Math.Clamp(v, 0, 1);
        v = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
        return (byte)MathF.Round(255 * Math.Clamp(v * brightness, 0, 1));
    }

    public static Vector3 LinearToOklab(Vector3 c)
    {
        float l = MathF.Cbrt(0.4122214708f * c.X + 0.5363325363f * c.Y + 0.0514459929f * c.Z);
        float m = MathF.Cbrt(0.2119034982f * c.X + 0.6806995451f * c.Y + 0.1073969566f * c.Z);
        float s = MathF.Cbrt(0.0883024619f * c.X + 0.2817188376f * c.Y + 0.6299787005f * c.Z);
        return new(0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                   1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                   0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    public static Vector3 OklabToLinear(Vector3 c)
    {
        float l = c.X + 0.3963377774f * c.Y + 0.2158037573f * c.Z;
        float m = c.X - 0.1055613458f * c.Y - 0.0638541728f * c.Z;
        float s = c.X - 0.0894841775f * c.Y - 1.2914855480f * c.Z;
        (l, m, s) = (l * l * l, m * m * m, s * s * s);
        return Vector3.Clamp(new(4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s,
                                 -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s,
                                 -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s), Vector3.Zero, Vector3.One);
    }

    /// <summary>
    /// Mixes two OKLab colors. Halfway between, say, pink and cyan a plain mix is grey; this keeps most of the
    /// colorfulness the two ends have.
    /// </summary>
    public static Vector3 MixLab(Vector3 a, Vector3 b, float t)
    {
        var mixed = Vector3.Lerp(a, b, t);
        float chroma = MathF.Sqrt(mixed.Y * mixed.Y + mixed.Z * mixed.Z);
        float wanted = float.Lerp(MathF.Sqrt(a.Y * a.Y + a.Z * a.Z), MathF.Sqrt(b.Y * b.Y + b.Z * b.Z), t);
        // Whites have next to no color to keep, and must blend without a jump.
        float strength = Math.Clamp((wanted - 0.04f) / 0.06f, 0, 1);
        float gain = Math.Min(float.Lerp(1, wanted / Math.Max(chroma, 1e-5f), 0.95f * strength), 5);
        // Lighter colors can't be as colorful, so make a little room.
        mixed.X *= 1 - 0.18f * strength * Math.Clamp(1 - chroma / Math.Max(wanted, 0.001f), 0, 1);
        return new(mixed.X, mixed.Y * gain, mixed.Z * gain);
    }

    /// <summary>A little purer than on a screen: lamps make weak admixtures look stronger, which washes colors out.</summary>
    public static Vector3 Deepen(Vector3 c)
    {
        float top = Math.Max(c.X, Math.Max(c.Y, c.Z));
        if (top <= 1e-6f) return c;
        return new(Purer(c.X), Purer(c.Y), Purer(c.Z));
        float Purer(float v) => top * MathF.Pow(Math.Max(v, 0) / top, 1.35f);
    }
}
