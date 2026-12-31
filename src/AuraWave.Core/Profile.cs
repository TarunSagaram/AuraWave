using System.Text.Json;

namespace AuraWave.Core;

public enum EffectKind { Solid, Gradient, Flow, Noise, Wave, Breathe, Flicker, Comet, Ripple, Cycle }
public enum BlendMode { Normal, Add, Multiply }
public enum LampRegion { All, Keyboard, Edge }

/// <summary>One effect in a stack. Speeds are cycles per second at normal speed; Angle 0 runs left to right, 90 back to front.</summary>
public sealed record Layer(EffectKind Effect)
{
    public BlendMode Blend { get; init; } = BlendMode.Normal;
    public LampRegion Region { get; init; } = LampRegion.All;
    public float Opacity { get; init; } = 1;
    public float Speed { get; init; } = 0.1f;
    public float Scale { get; init; } = 1;
    public float Angle { get; init; }
    /// <summary>Shifts the layer along the palette.</summary>
    public float Offset { get; init; }
    /// <summary>How dark the dark parts of Wave, Breathe and Flicker get. 1 is fully off.</summary>
    public float Depth { get; init; } = 0.5f;
    /// <summary>How bright this layer's own colors are.</summary>
    public float Brightness { get; init; } = 1;
    /// <summary>How far this layer spills onto the lights around it.</summary>
    public float Softness { get; init; }
    public bool Hidden { get; init; }
    /// <summary>The lights this layer covers, by number. Without it, <see cref="Region"/> decides.</summary>
    public IReadOnlyList<int>? Lamps { get; init; }
    /// <summary>The layer's own colors. Without them it uses the profile's palette.</summary>
    public IReadOnlyList<RgbColor>? Colors { get; init; }

    public bool Covers(int lamp, bool isKeyboard) => Lamps?.Contains(lamp)
        ?? (Region == LampRegion.All || (Region == LampRegion.Keyboard) == isKeyboard);
}

/// <summary>A complete lighting look: layers from bottom to top, plus the settings the user can tune.</summary>
public sealed record Profile(string Name, IReadOnlyList<Layer> Layers)
{
    public const float MinSpeed = 0.25f, MaxSpeed = 2f, MinBrightness = 0.05f;
    public const int MaxLayers = 16;

    public int Version { get; init; } = 1;
    public string Collection { get; init; } = "Mine";
    public string Description { get; init; } = "";
    public string Palette { get; init; } = "Aurora";
    /// <summary>The colors of a palette the user made. They travel with the profile, so it looks the same on another PC.</summary>
    public IReadOnlyList<RgbColor>? PaletteColors { get; init; }
    public float Speed { get; init; } = 1;
    public float Brightness { get; init; } = 1;
    /// <summary>Keys painted by hand, by name. They lie on top of all layers, and only show on a keyboard with a light per key.</summary>
    public IReadOnlyDictionary<string, RgbColor>? KeyColors { get; init; }
    /// <summary>0 keeps each light distinct; 1 blends each light into its neighbours.</summary>
    public float Softness { get; init; } = 0.3f;

    public string ToJson() => JsonSerializer.Serialize(this, UserFile.Json);

    /// <summary>Reads a profile, pulling every number into its allowed range. Throws <see cref="FormatException"/> if it isn't one.</summary>
    public static Profile FromJson(string json)
    {
        Profile? p;
        try { p = JsonSerializer.Deserialize<Profile>(json, UserFile.Json); }
        catch (JsonException e) { throw new FormatException("This isn't a valid AuraWave profile.", e); }
        return Checked(p);
    }

    /// <summary>Makes a profile from outside safe to use, or refuses it.</summary>
    internal static Profile Checked(Profile? p)
    {
        if (p is null || p.Version != 1 || string.IsNullOrWhiteSpace(p.Name) || p.Layers is null
            || p.Layers.Count is 0 or > MaxLayers || p.Layers.Any(l => l is null))
            throw new FormatException("This isn't a valid AuraWave profile.");
        return p with
        {
            Name = UserFile.CleanText(p.Name, UserFile.MaxName),
            Collection = UserFile.CleanText(p.Collection, UserFile.MaxName),
            Description = UserFile.CleanText(p.Description, 200),
            PaletteColors = UserFile.CheckedColors(p.PaletteColors),
            Palette = p.PaletteColors is null ? Core.Palette.Find(p.Palette).Name : UserFile.CleanText(p.Palette, UserFile.MaxName),
            KeyColors = p.KeyColors?.Where(k => KeyboardLayout.Compact75.Keys.Any(x => x.Name == k.Key)).ToDictionary(k => k.Key, k => k.Value) is { Count: > 0 } keys ? keys : null,
            Speed = Math.Clamp(p.Speed, MinSpeed, MaxSpeed),
            Brightness = Math.Clamp(p.Brightness, MinBrightness, 1),
            Softness = Math.Clamp(p.Softness, 0, 1),
            Layers = p.Layers.Select(l => l with
            {
                Opacity = Math.Clamp(l.Opacity, 0, 1),
                Speed = Math.Clamp(l.Speed, -2, 2),
                Scale = Math.Clamp(l.Scale, 0, 8),
                Angle = Math.Clamp(l.Angle, -360, 360),
                Offset = Math.Clamp(l.Offset, -1, 1),
                Depth = Math.Clamp(l.Depth, 0, 1),
                Brightness = Math.Clamp(l.Brightness, 0, 1),
                Softness = Math.Clamp(l.Softness, 0, 1),
                Lamps = l.Lamps?.Where(i => i is >= 0 and < 256).Distinct().Order().ToArray(),
                Colors = UserFile.CheckedColors(l.Colors),
            }).ToArray(),
        };
    }
}
