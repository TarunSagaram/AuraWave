namespace AuraWave.Core;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static readonly RgbColor Black = new(0, 0, 0);
    public static readonly RgbColor White = new(255, 255, 255);

    /// <summary>Weighted brightness, 0 to 255.</summary>
    public double Brightness => 0.2126 * R + 0.7152 * G + 0.0722 * B;

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}
