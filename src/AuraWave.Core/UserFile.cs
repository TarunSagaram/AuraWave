using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuraWave.Core;

public sealed record MusicSetup(string Name, MusicSettings Settings);
public sealed record UserPalette(string Name, IReadOnlyList<RgbColor> Colors);

/// <summary>One thing the user made: a preset, a Music Vibe setup or a palette. Exactly one of the three is set.</summary>
public sealed record UserFile
{
    public const string Extension = ".aurawave";
    public const int MaxBytes = 64 * 1024, MaxName = 40, MaxColors = 8;

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        MaxDepth = 8,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false), new ColorConverter() },
    };

    [JsonIgnore] public Guid Id { get; init; } = Guid.NewGuid();
    public int AuraWave { get; init; } = 1;
    public Profile? Preset { get; init; }
    public MusicSetup? Music { get; init; }
    public UserPalette? Palette { get; init; }

    [JsonIgnore] public string Name => Preset?.Name ?? Music?.Name ?? Palette?.Name ?? "";

    public UserFile Renamed(string name)
    {
        name = CleanText(name, MaxName);
        if (name == "") return this;
        return this with { Preset = Preset is null ? null : Preset with { Name = name }, Music = Music is null ? null : Music with { Name = name }, Palette = Palette is null ? null : Palette with { Name = name } };
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>
    /// Reads a file that may come from anyone. Unknown things are refused and every number is pulled into range.
    /// A file holds only settings: what they look like still goes through the limiter like everything else.
    /// </summary>
    public static UserFile FromJson(string json)
    {
        UserFile? f;
        try { f = json.Length > MaxBytes ? null : JsonSerializer.Deserialize<UserFile>(json, Json); }
        catch (JsonException e) { throw new FormatException("This isn't a valid AuraWave file.", e); }
        if (f is null || f.AuraWave != 1 || (f.Preset is null ? 0 : 1) + (f.Music is null ? 0 : 1) + (f.Palette is null ? 0 : 1) != 1)
            throw new FormatException("This isn't a valid AuraWave file.");
        if (f.Preset is not null) return f with { Preset = Profile.Checked(f.Preset) };
        if (string.IsNullOrWhiteSpace(CleanText(f.Name, MaxName))) throw new FormatException("This AuraWave file has no name.");
        if (f.Palette is { } palette)
            return f with { Palette = new(CleanText(palette.Name, MaxName), CheckedColors(palette.Colors) ?? throw new FormatException("This palette has no colors.")) };
        var m = f.Music!.Settings ?? throw new FormatException("This isn't a valid AuraWave file.");
        return f with
        {
            Music = new(CleanText(f.Name, MaxName), m with
            {
                PaletteColors = CheckedColors(m.PaletteColors),
                Palette = m.PaletteColors is null ? Core.Palette.Find(m.Palette).Name : CleanText(m.Palette, MaxName),
                Sensitivity = Math.Clamp(m.Sensitivity, MusicSettings.MinSensitivity, MusicSettings.MaxSensitivity),
                Smoothness = Math.Clamp(m.Smoothness, 0, 1),
                Brightness = Math.Clamp(m.Brightness, Profile.MinBrightness, 1),
            }),
        };
    }

    /// <summary>One line without control or invisible formatting characters.</summary>
    public static string CleanText(string? text, int max)
    {
        var clean = new string((text ?? "").Take(1000).Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse)).ToArray()).Trim();
        if (clean.Length > max) clean = clean[..(char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max)].Trim();
        return clean;
    }

    internal static IReadOnlyList<RgbColor>? CheckedColors(IReadOnlyList<RgbColor>? colors) => colors switch
    {
        null => null,
        { Count: 0 or > MaxColors } => throw new FormatException($"A palette needs 1 to {MaxColors} colors."),
        _ => colors.ToArray(),
    };

    private sealed class ColorConverter : JsonConverter<RgbColor>
    {
        public override RgbColor Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && reader.GetString() is ['#', .. { Length: 6 } hex]
            && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)
                ? new((byte)(v >> 16), (byte)(v >> 8), (byte)v)
                : throw new JsonException("A color must look like #12AB34.");

        public override void Write(Utf8JsonWriter writer, RgbColor value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
