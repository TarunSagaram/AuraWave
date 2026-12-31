using System.Numerics;

namespace AuraWave.Core;

/// <summary>One key of a keyboard. Places and widths are in key units: a letter key is 1 wide.</summary>
public sealed record Key(string Name, float X, float Y, float Width)
{
    public Vector2 Middle => new(X + Width / 2, Y + 0.5f);
}

/// <summary>Where the keys of a keyboard are, one lamp under each.</summary>
public sealed record KeyboardLayout(string Name, float Width, float Height, IReadOnlyList<Key> Keys)
{
    /// <summary>Metres from the middle of one key to the next on a normal keyboard.</summary>
    public const float KeyPitch = 0.01905f;

    /// <summary>The 82 keys of a Kreo Hive 75.</summary>
    public static KeyboardLayout Compact75 { get; } = new("75% keyboard", 16, 6,
    [
        .. Row(0, "Esc", "0.5", "F1", "F2", "F3", "F4", "0.5", "F5", "F6", "F7", "F8", "0.5", "F9", "F10", "F11", "F12", "0.5", "Delete"),
        .. Row(1, "`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace:2", "Insert"),
        .. Row(2, "Tab:1.5", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\:1.5", "End"),
        .. Row(3, "Caps Lock:1.75", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter:2.25", "Page Up"),
        .. Row(4, "Left Shift:2.25", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "Right Shift:1.75", "Up", "Page Down"),
        .. Row(5, "Left Ctrl:1.25", "Windows:1.25", "Left Alt:1.25", "Space:6.25", "Right Alt", "Fn", "Right Ctrl", "Left", "Down", "Right"),
    ]);

    /// <summary>The keys as lamps. Each also stands in for the laptop keyboard zone at the same place, so looks made for the laptop fit.</summary>
    public IReadOnlyList<LampInfo> ToLamps(int laptopZones = 4) => Keys.Select((k, i) =>
        new LampInfo(i, new Vector3(k.Middle * KeyPitch, 0), "Control") { Follows = Math.Min((int)(k.Middle.X / Width * laptopZones), laptopZones - 1), Key = k.Name }).ToArray();

    /// <summary>All keys in the same row.</summary>
    public IEnumerable<Key> RowOf(Key key) => Keys.Where(k => k.Y == key.Y);

    /// <summary>The key itself and the one above or below it in every other row.</summary>
    public IEnumerable<Key> ColumnOf(Key key) => Keys.Where(k => k == key || k.Y != key.Y && k.X <= key.Middle.X && key.Middle.X < k.X + k.Width);

    /// <summary>Keys that belong together, by name.</summary>
    public IReadOnlyList<(string Name, IReadOnlyList<Key> Keys)> Groups =>
    [
        Pick("Letters", k => k.Name.Length == 1 && char.IsAsciiLetter(k.Name[0])),
        Pick("Numbers", k => k.Name.Length == 1 && char.IsAsciiDigit(k.Name[0])),
        Pick("F keys", k => k.Name.Length > 1 && k.Name[0] == 'F' && char.IsAsciiDigit(k.Name[1])),
        Pick("Symbols", k => k.Name.Length == 1 && !char.IsAsciiLetterOrDigit(k.Name[0])),
        Pick("WASD", k => k.Name is "W" or "A" or "S" or "D"),
        Pick("Arrows", k => k.Name is "Up" or "Down" or "Left" or "Right"),
        Pick("Side keys", k => k.Name is "Esc" or "Tab" or "Caps Lock" or "Backspace" or "Enter" or "Fn" or "Windows" or "Delete" or "Insert" or "End" or "Page Up" or "Page Down"
            || k.Name.EndsWith("Shift") || k.Name.EndsWith("Ctrl") || k.Name.EndsWith("Alt")),
        Pick("Space bar", k => k.Name == "Space"),
        Pick("All keys", _ => true),
    ];

    private (string, IReadOnlyList<Key>) Pick(string name, Func<Key, bool> which) => (name, Keys.Where(which).ToArray());

    /// <summary>"Name:width" for a key, or "0.5" for a gap. A lone digit is a key.</summary>
    private static IEnumerable<Key> Row(int y, params string[] parts)
    {
        float x = 0;
        foreach (string part in parts)
        {
            if (part == "0.5") { x += 0.5f; continue; }
            string[] split = part.Split(':');
            float width = split.Length == 2 ? float.Parse(split[1], System.Globalization.CultureInfo.InvariantCulture) : 1;
            yield return new Key(split[0], x, y, width);
            x += width;
        }
    }
}
