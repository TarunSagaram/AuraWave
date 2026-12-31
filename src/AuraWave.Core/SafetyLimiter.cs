namespace AuraWave.Core;

/// <summary>
/// Turns requested colors into colors that are safe to send. For every lamp:
/// <list type="bullet">
/// <item>Changes are faded: a full off-to-on change takes at least the fade time.</item>
/// <item>Red, green, blue and overall brightness may each change direction at most once per
/// <see cref="MinReversalInterval"/>. A bright-dark-bright cycle needs two changes of direction,
/// so it can never happen more than 3 times a second.</item>
/// <item>Frames are never closer together than the device's own minimum interval.</item>
/// </list>
/// These are floors: callers can ask for slower fades, never for faster ones. Not thread-safe.
/// </summary>
public sealed class SafetyLimiter
{
    public static readonly TimeSpan MinFadeTime = TimeSpan.FromMilliseconds(400);
    public static readonly TimeSpan MinReversalInterval = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan MinFrameInterval = TimeSpan.FromMilliseconds(33);

    /// <summary>Wobble smaller than this (about 4%) is not visible and does not count as a change of direction.</summary>
    private const double Deadband = 10;

    private readonly TimeProvider _time;
    private readonly long _start;
    private readonly double _fadeSeconds;
    private readonly Lamp[] _lamps;
    private readonly RgbColor[] _targets;
    private TimeSpan? _lastFrame;

    public SafetyLimiter(int lampCount, TimeSpan deviceMinUpdateInterval, TimeSpan? fadeTime = null, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lampCount);
        _time = time ?? TimeProvider.System;
        _start = _time.GetTimestamp();
        FrameInterval = Max(deviceMinUpdateInterval, MinFrameInterval);
        _fadeSeconds = Max(fadeTime ?? MinFadeTime, MinFadeTime).TotalSeconds;
        _targets = new RgbColor[lampCount];
        _lamps = new Lamp[lampCount];
        for (int i = 0; i < lampCount; i++) _lamps[i] = new Lamp();
    }

    /// <summary>Shortest time between two frames.</summary>
    public TimeSpan FrameInterval { get; }

    /// <summary>True when every lamp has finished fading to its requested color.</summary>
    public bool IsSettled
    {
        get
        {
            for (int i = 0; i < _lamps.Length; i++)
                if (_lamps[i].Output != _targets[i]) return false;
            return true;
        }
    }

    public void SetTarget(int lamp, RgbColor color) => _targets[lamp] = color;

    public void SetAll(RgbColor color) => Array.Fill(_targets, color);

    /// <summary>Returns the next frame to send, or null if it is too early for one.</summary>
    public SafeFrame? NextFrame()
    {
        TimeSpan now = _time.GetElapsedTime(_start);
        TimeSpan elapsed = FrameInterval;
        if (_lastFrame is { } last)
        {
            elapsed = now - last;
            if (elapsed < FrameInterval) return null;
        }
        _lastFrame = now;

        // After a stall, carry on from where the fade was instead of jumping ahead.
        elapsed = elapsed > 2 * FrameInterval ? 2 * FrameInterval : elapsed;
        double maxStep = 255 * elapsed.TotalSeconds / _fadeSeconds;

        var output = new RgbColor[_lamps.Length];
        for (int i = 0; i < _lamps.Length; i++)
        {
            _lamps[i].MoveToward(_targets[i], maxStep, now);
            output[i] = _lamps[i].Output;
        }
        return new SafeFrame(output);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private sealed class Lamp
    {
        private double _r, _g, _b;
        private readonly Signal[] _signals = [new(), new(), new(), new()]; // R, G, B, brightness

        public RgbColor Output { get; private set; }

        public void MoveToward(RgbColor target, double maxStep, TimeSpan now)
        {
            double dr = target.R - _r, dg = target.G - _g, db = target.B - _b;
            double largest = Math.Max(Math.Abs(dr), Math.Max(Math.Abs(dg), Math.Abs(db)));
            if (largest == 0) return;

            // Scale all channels together so the lamp moves in a straight line between colors.
            double k = largest <= maxStep ? 1 : maxStep / largest;
            double r = k == 1 ? target.R : _r + dr * k;
            double g = k == 1 ? target.G : _g + dg * k;
            double b = k == 1 ? target.B : _b + db * k;
            double brightness = 0.2126 * r + 0.7152 * g + 0.0722 * b;

            // Too soon for one of them to turn around: hold the whole lamp until it is allowed.
            if (_signals[0].TooSoon(r, now) || _signals[1].TooSoon(g, now)
                || _signals[2].TooSoon(b, now) || _signals[3].TooSoon(brightness, now)) return;

            (_r, _g, _b) = (r, g, b);
            _signals[0].Accept(r, now);
            _signals[1].Accept(g, now);
            _signals[2].Accept(b, now);
            _signals[3].Accept(brightness, now);
            Output = new RgbColor((byte)Math.Round(r), (byte)Math.Round(g), (byte)Math.Round(b));
        }
    }

    /// <summary>Tracks which way a value is heading and the furthest point it reached.</summary>
    private sealed class Signal
    {
        private int _direction = 1; // lamps start dark, so the first move is up
        private double _extreme;
        private TimeSpan? _lastReversal;

        private bool Reverses(double value) => (_extreme - value) * _direction > Deadband;

        public bool TooSoon(double value, TimeSpan now) =>
            Reverses(value) && _lastReversal is { } last && now - last < MinReversalInterval;

        public void Accept(double value, TimeSpan now)
        {
            if (Reverses(value))
            {
                _direction = -_direction;
                _lastReversal = now;
                _extreme = value;
            }
            else if ((value - _extreme) * _direction > 0)
            {
                _extreme = value;
            }
        }
    }
}
