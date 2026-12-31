using System.Numerics;

namespace AuraWave.Core;

/// <param name="Position">Metres from the device's top-left corner, as the device reports it.</param>
public sealed record LampInfo(int Index, Vector3 Position, string Purposes);

/// <summary>
/// A set of lamps. The only way to change colors is <see cref="Apply"/>, which takes a
/// <see cref="SafeFrame"/>, and only <see cref="SafetyLimiter"/> can create one.
/// </summary>
public interface ILampDevice : IDisposable
{
    string Name { get; }
    IReadOnlyList<LampInfo> Lamps { get; }
    TimeSpan MinUpdateInterval { get; }

    /// <summary>True while the system lets this app control the lamps.</summary>
    bool IsAvailable { get; }
    event EventHandler? AvailabilityChanged;

    void Apply(SafeFrame frame);
}

/// <summary>One color per lamp, already checked by <see cref="SafetyLimiter"/>.</summary>
public sealed class SafeFrame
{
    private readonly RgbColor[] _colors;
    internal SafeFrame(RgbColor[] colors) => _colors = colors;
    public ReadOnlySpan<RgbColor> Colors => _colors;
}
