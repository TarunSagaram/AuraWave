using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuraWave.Core;

public enum EffectKind { Solid, Gradient, Flow, Noise, Wave, Breathe, Flicker, Comet }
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
}

/// <summary>A complete lighting look: layers from bottom to top, plus the settings the user can tune.</summary>
public sealed record Profile(string Name, IReadOnlyList<Layer> Layers)
{
    public const float MinSpeed = 0.25f, MaxSpeed = 2f, MinBrightness = 0.05f;
    public const int MaxLayers = 16;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public int Version { get; init; } = 1;
    public string Collection { get; init; } = "Mine";
    public string Description { get; init; } = "";
    public string Palette { get; init; } = "Aurora";
    public float Speed { get; init; } = 1;
    public float Brightness { get; init; } = 1;
    /// <summary>0 keeps each light distinct; 1 blends each light into its neighbours.</summary>
    public float Softness { get; init; } = 0.3f;

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a profile, pulling every number into its allowed range. Throws <see cref="FormatException"/> if it isn't one.</summary>
    public static Profile FromJson(string json)
    {
        Profile? p;
        try { p = JsonSerializer.Deserialize<Profile>(json, Json); }
        catch (JsonException e) { throw new FormatException("This isn't a valid AuraWave profile.", e); }
        if (p is null || p.Version != 1 || string.IsNullOrWhiteSpace(p.Name) || p.Layers is null
            || p.Layers.Count is 0 or > MaxLayers || p.Layers.Any(l => l is null))
            throw new FormatException("This isn't a valid AuraWave profile.");
        return p with
        {
            Palette = Core.Palette.Find(p.Palette).Name,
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
            }).ToArray(),
        };
    }
}
