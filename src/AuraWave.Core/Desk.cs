using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuraWave.Core;

public enum KeyboardPlace { Front, Left, Right }

public enum SyncMode
{
    /// <summary>The laptop and the keyboard are one picture: a wave leaves one and carries on over the other.</summary>
    OneSurface,
    /// <summary>Both show the whole look, each on its own.</summary>
    Matching,
    /// <summary>Each has a look of its own.</summary>
    Separate,
}

/// <summary>What part of a picture a device shows, and where movements start.</summary>
/// <param name="Offset">Metres from the picture's top-left corner to the device's.</param>
/// <param name="Size">Metres. The whole picture.</param>
/// <param name="Origin">Metres. Where bass and drops start in music.</param>
/// <param name="Reach">Metres from there to the furthest light.</param>
public sealed record Surface(Vector2 Offset, Vector2 Size, Vector2 Origin, float Reach);

/// <summary>How the laptop and the keyboard stand on the desk and work together. Places are metres from the top-left of both.</summary>
public sealed record Desk
{
    /// <summary>The Hive kept up with 30 updates a second in its test; the most used is a fifth below that.</summary>
    public const int MinRate = 5, MaxRate = 24, DefaultRate = 20;
    public const float MinBrightness = 0.1f;
    public static readonly Vector2 LaptopSize = new(0.360f, 0.265f);
    private const float Gap = 0.04f, Rim = 0.007f;

    public KeyboardPlace Place { get; init; } = KeyboardPlace.Front;
    public SyncMode Sync { get; init; } = SyncMode.OneSurface;
    /// <summary>How many times a second the keyboard gets new colors.</summary>
    public int KeyboardRate { get; init; } = DefaultRate;
    /// <summary>For the real keyboard. Below full, because the test only used dim light.</summary>
    public float KeyboardBrightness { get; init; } = 0.6f;

    /// <summary>The keyboard with its case.</summary>
    public static Vector2 KeyboardSize(KeyboardLayout layout) => new Vector2(layout.Width, layout.Height) * KeyboardLayout.KeyPitch + new Vector2(2 * Rim);

    [JsonIgnore] public TimeSpan KeyboardInterval => TimeSpan.FromSeconds(1.0 / KeyboardRate);

    public (Vector2 Size, Vector2 Laptop, Vector2 Keyboard) Arrange(KeyboardLayout layout)
    {
        Vector2 l = LaptopSize, k = KeyboardSize(layout);
        if (Place == KeyboardPlace.Front)
        {
            float width = Math.Max(l.X, k.X);
            return (new(width, l.Y + Gap + k.Y), new((width - l.X) / 2, 0), new((width - k.X) / 2, l.Y + Gap));
        }
        float height = Math.Max(l.Y, k.Y), laptopY = (height - l.Y) / 2, keyboardY = (height - k.Y) / 2;
        var size = new Vector2(l.X + Gap + k.X, height);
        return Place == KeyboardPlace.Left ? (size, new(k.X + Gap, laptopY), new(0, keyboardY)) : (size, new(0, laptopY), new(l.X + Gap, keyboardY));
    }

    /// <summary>The part of the shared picture each device shows, or null for both when each has its own picture.</summary>
    public (Surface? Laptop, Surface? Keyboard) Surfaces(KeyboardLayout layout, IReadOnlyList<LampInfo> laptopLamps)
    {
        if (Sync != SyncMode.OneSurface) return (null, null);
        var (size, laptop, keyboard) = Arrange(layout);
        var keys = keyboard + new Vector2(Rim);
        var origin = keyboard + KeyboardSize(layout) / 2; // the keyboard is under the hands
        float reach = laptopLamps.Max(x => Vector2.Distance(laptop + new Vector2(x.Position.X, x.Position.Y), origin));
        return (new(laptop, size, origin, reach), new(keys, size, origin, reach));
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Anything unreadable gives the normal desk.</summary>
    public static Desk FromJson(string json)
    {
        try
        {
            var d = JsonSerializer.Deserialize<Desk>(json, Json);
            return d is null || !Enum.IsDefined(d.Place) || !Enum.IsDefined(d.Sync) ? new() : d with { KeyboardRate = Math.Clamp(d.KeyboardRate, MinRate, MaxRate), KeyboardBrightness = d.KeyboardBrightness is >= MinBrightness and <= 1 ? d.KeyboardBrightness : 0.6f };
        }
        catch (JsonException) { return new(); }
    }
}
