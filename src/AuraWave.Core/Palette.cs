using System.Numerics;
using System.Runtime.CompilerServices;

namespace AuraWave.Core;

/// <summary>A named loop of colors. Sampling wraps round, so moving effects never show a seam.</summary>
public sealed class Palette
{
    private readonly Vector3[] _lab;

    public Palette(string name, params RgbColor[] colors)
    {
        if (colors.Length == 0) throw new ArgumentException("A palette needs at least one color.", nameof(colors));
        Name = name;
        Colors = colors;
        _lab = colors.Select(c => ColorMath.LinearToOklab(ColorMath.ToLinear(c))).ToArray();
    }

    public string Name { get; }
    public IReadOnlyList<RgbColor> Colors { get; }

    /// <summary>The color at a point on the loop; 0 and 1 are the same place.</summary>
    public RgbColor At(float position) => ColorMath.FromLinear(Sample(position));

    internal Vector3 Sample(float position)
    {
        float x = (position - MathF.Floor(position)) * _lab.Length;
        int i = (int)x % _lab.Length;
        return ColorMath.OklabToLinear(Vector3.Lerp(_lab[i], _lab[(i + 1) % _lab.Length], x - MathF.Floor(x)));
    }

    public static IReadOnlyList<Palette> BuiltIn { get; } =
    [
        Make("Aurora", 0x00E5A0, 0x00B8D9, 0x6A4CFF, 0x19F08B),
        Make("Ocean", 0x001E6E, 0x0062D6, 0x00B4D8, 0x0A3FA8),
        Make("Candle", 0xFF7A18, 0xFFA63D, 0xFF5E0A),
        Make("Sakura", 0xFF7EB6, 0xFFC2DC, 0xE0559A, 0xFFA3C7),
        Make("Synthwave", 0xFF2E93, 0x8A2BFF, 0x1FC8FF, 0x5B1FD6),
        Make("Neon", 0xFF0A78, 0x00F0FF, 0x9D00FF, 0x0070FF),
        Make("Sunset", 0xFF5A1F, 0xFF2F6D, 0x7A2BD6, 0xFFA62B),
        Make("Rainbow", 0xFF0000, 0xFFB300, 0x3DFF00, 0x00FFD0, 0x0040FF, 0xD400FF),
        Make("Lava", 0xFF2A00, 0x8C0A00, 0xFF7B00, 0xC41200),
        Make("Forest", 0x1FAF4B, 0x0B6B3A, 0x9BD838, 0x128C5E),
        Make("Lavender", 0xA78BFA, 0x6D5BD0, 0xD8B4FE, 0x818CF8),
        Make("White", 0xFFF4E8),
    ];

    /// <summary>Finds a built-in palette; an unknown name gives the first one.</summary>
    public static Palette Find(string? name) =>
        BuiltIn.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? BuiltIn[0];

    private static readonly ConditionalWeakTable<IReadOnlyList<RgbColor>, Palette> Made = [];

    /// <summary>The user's own colors if there are any, otherwise the built-in palette with this name.</summary>
    public static Palette Find(string? name, IReadOnlyList<RgbColor>? colors) =>
        colors is { Count: > 0 } ? Made.GetValue(colors, c => new Palette("", [.. c])) : Find(name);

    private static Palette Make(string name, params int[] hex) =>
        new(name, hex.Select(h => new RgbColor((byte)(h >> 16), (byte)(h >> 8), (byte)h)).ToArray());
}
