using System.Numerics;

namespace AuraWave.Core;

/// <summary>A stand-in for the G615JHR, with the lamp positions and purposes the real one reports.</summary>
public sealed class SimulatedLampDevice : ILampDevice
{
    private static readonly (int X, int Y, int Z, string Purposes)[] Layout =
    [
        (65, 99, 9, "Control"), (140, 99, 9, "Control"), (214, 99, 9, "Control"), (289, 99, 9, "Control"),
        (354, 0, 20, "Accent"), (6, 0, 20, "Accent"), (360, 0, 20, "Accent"), (0, 0, 20, "Accent"),
        (360, 6, 20, "Branding"), (0, 6, 20, "Branding"), (360, 259, 20, "Branding"), (0, 259, 20, "Branding"),
        (360, 265, 20, "Branding"), (0, 265, 20, "Branding"), (354, 265, 20, "Branding"), (6, 265, 20, "Branding"),
    ];

    private readonly TimeProvider _time;
    private readonly long _start;
    private readonly bool _keepHistory;
    private readonly List<(TimeSpan Time, RgbColor[] Colors)> _frames = [];
    private bool _available = true;

    /// <param name="keepHistory">Tests keep every frame; a long-running app should not.</param>
    public SimulatedLampDevice(TimeSpan? minUpdateInterval = null, TimeProvider? time = null, bool keepHistory = true)
    {
        _time = time ?? TimeProvider.System;
        _start = _time.GetTimestamp();
        _keepHistory = keepHistory;
        MinUpdateInterval = minUpdateInterval ?? TimeSpan.FromMilliseconds(10);
        Lamps = Layout.Select((l, i) => new LampInfo(i, new Vector3(l.X, l.Y, l.Z) / 1000, l.Purposes)).ToArray();
        Current = new RgbColor[Lamps.Count];
    }

    public string Name => "Simulated 16-lamp laptop";
    public IReadOnlyList<LampInfo> Lamps { get; }
    public TimeSpan MinUpdateInterval { get; }
    public event EventHandler? AvailabilityChanged;

    /// <summary>What the lamps show now.</summary>
    public RgbColor[] Current { get; private set; }

    /// <summary>Every frame received, with the time it arrived.</summary>
    public IReadOnlyList<(TimeSpan Time, RgbColor[] Colors)> Frames => _frames;

    public bool IsAvailable
    {
        get => _available;
        set
        {
            if (_available == value) return;
            _available = value;
            AvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Apply(SafeFrame frame)
    {
        Current = frame.Colors.ToArray();
        if (_keepHistory) _frames.Add((_time.GetElapsedTime(_start), Current));
    }

    public void Dispose() { }
}
