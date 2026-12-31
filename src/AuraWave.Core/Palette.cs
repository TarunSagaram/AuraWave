using System.Numerics;
using System.Runtime.CompilerServices;

namespace AuraWave.Core;

/// <summary>A named loop of colors. Sampling wraps round, so moving effects never show a seam.</summary>
public sealed class Palette
{
    /// <summary>Not one palette: during a song, music moves through many that go together.</summary>
    public const string AutoMix = "Auto mix";
    /// <summary>The colors of the current song's cover. The app fills them in.</summary>
    public const string AlbumArt = "Album art";

    private readonly Vector3[] _lab;

    public Palette(string name, params RgbColor[] colors)
    {
        if (colors.Length == 0) throw new ArgumentException("A palette needs at least one color.", nameof(colors));
        Name = name;
        Colors = colors;
        _lab = colors.Select(c => ColorMath.LinearToOklab(ColorMath.ToLinear(c))).ToArray();
    }

    public string Name { get; }
    /// <summary>For finding it in the list, such as "Neon" or "Warm".</summary>
    public string Group { get; private init; } = "";
    public IReadOnlyList<RgbColor> Colors { get; }

    /// <summary>The color at a point on the loop; 0 and 1 are the same place.</summary>
    public RgbColor At(float position) => ColorMath.FromLinear(Sample(position));

    internal Vector3 Sample(float position) => ColorMath.OklabToLinear(SampleLab(position));

    internal Vector3 SampleLab(float position)
    {
        float x = (position - MathF.Floor(position)) * _lab.Length;
        int i = (int)x % _lab.Length;
        return ColorMath.MixLab(_lab[i], _lab[(i + 1) % _lab.Length], x - MathF.Floor(x));
    }

    /// <summary>True if the two share a similar color, so moving from one to the other feels natural.</summary>
    internal bool GoesWith(Palette other) => _lab.Any(a => other._lab.Any(b => Vector3.Distance(a, b) < 0.1f));

    public static IReadOnlyList<Palette> BuiltIn { get; } =
    [
        Make("Synthwave", "Neon", 0xFF2E93, 0x8A2BFF, 0x1FC8FF, 0x5B1FD6),
        Make("Neon", "Neon", 0xFF0A78, 0x00F0FF, 0x9D00FF, 0x0070FF),
        Make("Cyberpunk", "Neon", 0xFFE600, 0xFF0A6C, 0x00E5FF, 0x7A00FF),
        Make("Electric", "Neon", 0x0050FF, 0x00FFE0, 0x7B00FF, 0x00A2FF),
        Make("Acid", "Neon", 0xB6FF00, 0x00FF6A, 0xFFE600, 0x00FFC8),
        Make("Arcade", "Neon", 0xFF0055, 0xFFD000, 0x00FF85, 0x0066FF, 0xC800FF),
        Make("Laser", "Neon", 0xFF0030, 0xFF00C8, 0x5A00FF, 0xFF0080),
        Make("Hologram", "Neon", 0x00FFD5, 0x3D7BFF, 0xE800FF, 0x00B3FF, 0x8CFF66),

        Make("Sunset", "Warm", 0xFF5A1F, 0xFF2F6D, 0x7A2BD6, 0xFFA62B),
        Make("Candle", "Warm", 0xFF7A18, 0xFFA63D, 0xFF5E0A, 0xFF8C1F),
        Make("Lava", "Warm", 0xFF2A00, 0x8C0A00, 0xFF7B00, 0xC41200),
        Make("Ember", "Warm", 0xFF4400, 0xFFB000, 0xC2001A, 0xFF7300),
        Make("Desert", "Warm", 0xFF9A3C, 0xD94E1F, 0xFFC93C, 0xB5305A),
        Make("Honey", "Warm", 0xFFB300, 0xFF8000, 0xFFD84D, 0xE65C00),
        Make("Rose Gold", "Warm", 0xFF7A66, 0xFFB08A, 0xE0466B, 0xFFC46B),

        Make("Ocean", "Cool", 0x001E6E, 0x0062D6, 0x00B4D8, 0x0A3FA8),
        Make("Glacier", "Cool", 0x5CE1FF, 0x0091FF, 0x70E6FF, 0x0057D9),
        Make("Lagoon", "Cool", 0x00FFC2, 0x0099CC, 0x00D4B0, 0x005CFF),
        Make("Violet Ice", "Cool", 0x7A5CFF, 0x4DD2FF, 0xB04DFF, 0x2E6BFF),
        Make("Twilight", "Cool", 0x3D2BFF, 0x9A2BFF, 0x006EFF, 0x6A00C9),
        Make("Mint Breeze", "Cool", 0x00FFA0, 0x00E0FF, 0x5CFFD1, 0x00A3E0),

        Make("Aurora", "Nature", 0x00E5A0, 0x00B8D9, 0x6A4CFF, 0x19F08B),
        Make("Forest", "Nature", 0x1FAF4B, 0x0B6B3A, 0x9BD838, 0x128C5E),
        Make("Autumn", "Nature", 0xE05A00, 0xB3261E, 0xF2A900, 0x7A8C1F),
        Make("Coral Reef", "Nature", 0xFF5C5C, 0x00C9B1, 0xFFA04D, 0x0086E0, 0xFF4F9A),
        Make("Jungle", "Nature", 0x00B84A, 0xC4F000, 0x007A5E, 0xFFB300),
        Make("Northern Sky", "Nature", 0x00FF9D, 0x2D3BFF, 0x00C2FF, 0xB300FF),

        Make("Sakura", "Pastel", 0xFF7EB6, 0xFFC2DC, 0xE0559A, 0xFFA3C7),
        Make("Lavender", "Pastel", 0xA78BFA, 0x6D5BD0, 0xD8B4FE, 0x818CF8),
        Make("Cotton Candy", "Pastel", 0xFF8AD8, 0x7AC8FF, 0xC79BFF, 0x8CF0FF),
        Make("Peach", "Pastel", 0xFFB08F, 0xFF8FA3, 0xFFD08A, 0xFF9E7A),
        Make("Sorbet", "Pastel", 0xFF8FA8, 0xFFD27A, 0x8FF0B4, 0x8FC4FF, 0xD59BFF),
        Make("Seafoam", "Pastel", 0x8FF5D2, 0x7ADCF0, 0xB6F7A8, 0x8FC2FF),
        Make("White", "Pastel", 0xFFF4E8, 0xFFE3C2, 0xFFFFFF, 0xE8F0FF),

        Make("Midnight", "Dark", 0x1400A8, 0x4B0082, 0x00308F, 0x2A00D4),
        Make("Blood Moon", "Dark", 0x8F0010, 0x3D0026, 0xC41E00, 0x5C0014),
        Make("Deep Purple", "Dark", 0x4A0090, 0x8A0070, 0x260080, 0x6600B8),
        Make("Abyss", "Dark", 0x003C5C, 0x006650, 0x00208C, 0x00607A),
        Make("Dark Forest", "Dark", 0x00521E, 0x2E5C00, 0x004D40, 0x146B00),
        Make("Embers at Night", "Dark", 0x7A1C00, 0xB34700, 0x4D0011, 0x8F2B00),

        Make("Rainbow", "Multi-color", 0xFF0000, 0xFFB300, 0x3DFF00, 0x00FFD0, 0x0040FF, 0xD400FF),
        Make("Carnival", "Multi-color", 0xFF1744, 0xFFC400, 0x00E676, 0x2979FF, 0xD500F9),
        Make("Tropical", "Multi-color", 0xFF3D7F, 0xFF9E00, 0x00E0A4, 0x00A8FF, 0xFFE100),
        Make("Candy Shop", "Multi-color", 0xFF2EA6, 0x00D9FF, 0xFFD400, 0x9A3DFF, 0x2EFF9A),
        Make("Primary", "Multi-color", 0xFF0000, 0xFFC800, 0x0048FF, 0x00C853),
        Make("Peacock", "Multi-color", 0x00B8A9, 0x5B2BE0, 0x00D65B, 0x0077FF, 0xD4AF00),
        Make("Galaxy", "Multi-color", 0x5A00FF, 0xFF1FA8, 0x0084FF, 0xFF7A2B, 0x00E1D9),
        Make("Festival", "Multi-color", 0xFF4D00, 0xE6007E, 0x3D00FF, 0x00D0FF, 0xA6FF00, 0xFFC800),
    ];

    /// <summary>Extra choices that only make sense with music.</summary>
    public static IReadOnlyList<Palette> ForMusic { get; } =
    [
        Make(AutoMix, "Music", 0x00E5A0, 0x1FC8FF, 0x8A2BFF, 0xFF2E93, 0xFF7B00),
        Make("Full spectrum", "Music", 0xFF0000, 0xFF6A00, 0xFFD500, 0x6BFF00, 0x00FF6E, 0x00F2FF, 0x0084FF, 0x2F00FF, 0xA600FF, 0xFF00B7),
        Make(AlbumArt, "Music", 0x4C6FFF, 0xB04DFF, 0x00C2C7, 0xFF7A59),
    ];

    public static IReadOnlyList<string> Groups { get; } = BuiltIn.Select(p => p.Group).Distinct().ToArray();

    /// <summary>Finds a built-in palette; an unknown name gives Aurora.</summary>
    public static Palette Find(string? name) =>
        BuiltIn.Concat(ForMusic).FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? BuiltIn.First(p => p.Name == "Aurora");

    private static readonly ConditionalWeakTable<IReadOnlyList<RgbColor>, Palette> Made = [];

    /// <summary>The user's own colors if there are any, otherwise the built-in palette with this name.</summary>
    public static Palette Find(string? name, IReadOnlyList<RgbColor>? colors) =>
        colors is { Count: > 0 } ? Made.GetValue(colors, c => new Palette("", [.. c])) : Find(name);

    private static Palette Make(string name, string group, params int[] hex) =>
        new(name, hex.Select(h => new RgbColor((byte)(h >> 16), (byte)(h >> 8), (byte)h)).ToArray()) { Group = group };
}
