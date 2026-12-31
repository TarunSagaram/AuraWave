namespace AuraWave.Core;

/// <summary>
/// Drives one device through its limiter. Call <see cref="Tick"/> often; it sends a frame only
/// when one is due and the system lets this app control the lamps.
/// </summary>
public sealed class LightingSession : IDisposable
{
    /// <summary>Control must be steady for this long before sending, so quick on/off control changes can't flash the lamps.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);

    /// <summary>How often an unchanged color is sent again.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly ILampDevice _device;
    private readonly SafetyLimiter _limiter;
    private readonly TimeProvider _time;
    private long? _availableSince;
    private long _lastSentAt;
    private RgbColor[]? _lastSent;
    private volatile bool _availabilityFlipped;

    public LightingSession(ILampDevice device, TimeSpan? fadeTime = null, TimeProvider? time = null)
    {
        _device = device;
        _time = time ?? TimeProvider.System;
        _limiter = new SafetyLimiter(device.Lamps.Count, device.MinUpdateInterval, fadeTime, _time);
        _device.AvailabilityChanged += OnAvailabilityChanged;
    }

    /// <summary>True while frames are reaching the lamps.</summary>
    public bool InControl => _device.IsAvailable
        && _availableSince is { } since && _time.GetElapsedTime(since) >= SettleTime;

    /// <summary>True if the last <see cref="Tick"/> took a new step, even one without a visible change.</summary>
    public bool Stepped { get; private set; }

    public bool IsSettled => _limiter.IsSettled;

    public void SetTarget(int lamp, RgbColor color) => _limiter.SetTarget(lamp, color);
    public void SetAll(RgbColor color) => _limiter.SetAll(color);

    /// <summary>Returns true if a frame was sent.</summary>
    public bool Tick()
    {
        Stepped = false;
        if (_availabilityFlipped)
        {
            _availabilityFlipped = false;
            _availableSince = null;
            _lastSent = null;
        }
        if (!_device.IsAvailable)
        {
            _availableSince = null;
            _lastSent = null;
            return false;
        }
        _availableSince ??= _time.GetTimestamp();
        if (!InControl || _limiter.NextFrame() is not { } frame) return false;
        Stepped = true;

        // A steady color doesn't need constant traffic: repeat it once per RefreshInterval.
        if (_lastSent is not null && frame.Colors.SequenceEqual(_lastSent)
            && _time.GetElapsedTime(_lastSentAt) < RefreshInterval) return false;
        _lastSent = frame.Colors.ToArray();
        _lastSentAt = _time.GetTimestamp();
        _device.Apply(frame);
        return true;
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e) => _availabilityFlipped = true;

    public void Dispose() => _device.AvailabilityChanged -= OnAvailabilityChanged;
}
