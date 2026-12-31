namespace AuraWave.Core;

/// <summary>Plays a profile, or follows music, on a device. Everything it sends goes through <see cref="LightingSession"/> and its limiter.</summary>
public sealed class EffectPlayer : IDisposable
{
    public static readonly TimeSpan CrossfadeTime = TimeSpan.FromMilliseconds(800);

    private readonly EffectEngine _engine;
    private readonly LightingSession _lights;
    private readonly TimeProvider _time;
    private readonly RgbColor[] _next, _shown, _from;
    private long _last, _fadeStart;
    private double _phase;
    private MusicVisualizer? _music;

    public EffectPlayer(ILampDevice device, Profile profile, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _engine = new EffectEngine(device.Lamps);
        _lights = new LightingSession(device, time: _time);
        Profile = profile;
        _next = new RgbColor[_engine.LampCount];
        _shown = new RgbColor[_engine.LampCount];
        _from = new RgbColor[_engine.LampCount];
        _last = _fadeStart = _time.GetTimestamp();
    }

    public Profile Profile { get; private set; }

    /// <summary>The colors the effect asks for, before the limiter.</summary>
    public ReadOnlySpan<RgbColor> Requested => _shown;

    /// <summary>Changes the look. Crossfade for a new preset or palette; not for a slider being dragged.</summary>
    public void Play(Profile profile, bool crossfade)
    {
        Profile = profile;
        if (_music is not null) crossfade = true;
        _music = null;
        if (crossfade) StartCrossfade();
    }

    /// <summary>Follows music instead of a profile, until <see cref="Play"/> is called.</summary>
    public void PlayMusic(MusicVisualizer music)
    {
        _music = music;
        StartCrossfade();
    }

    /// <summary>Fades from what is showing now to whatever is rendered next.</summary>
    public void StartCrossfade()
    {
        _shown.CopyTo(_from, 0);
        _fadeStart = _time.GetTimestamp();
    }

    public void Tick()
    {
        long now = _time.GetTimestamp();
        // Speed scales the step, not the total, so moving the speed slider never makes the effect jump.
        double step = Math.Min(_time.GetElapsedTime(_last, now).TotalSeconds, 0.1);
        _phase += step * Profile.Speed;
        _last = now;
        if (_music is not null) _music.Render(step, _next);
        else _engine.Render(Profile, _phase, _next);

        float mix = (float)Math.Min(_time.GetElapsedTime(_fadeStart, now) / CrossfadeTime, 1);
        for (int i = 0; i < _next.Length; i++)
        {
            _shown[i] = Mix(_from[i], _next[i], mix);
            _lights.SetTarget(i, _shown[i]);
        }
        _lights.Tick();
    }

    private static RgbColor Mix(RgbColor a, RgbColor b, float t) =>
        new((byte)MathF.Round(float.Lerp(a.R, b.R, t)), (byte)MathF.Round(float.Lerp(a.G, b.G, t)), (byte)MathF.Round(float.Lerp(a.B, b.B, t)));

    public void Dispose() => _lights.Dispose();
}
