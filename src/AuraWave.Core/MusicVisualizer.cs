using System.Numerics;

namespace AuraWave.Core;

public enum MusicStyle { Immersive, Fireworks, Orbit, Rise, Spectrum, BassPulse, Flow, Stereo }
public enum MusicIntensity { Chill, Vibe, Party }

public sealed record MusicSettings
{
    public const float MinSensitivity = 0.5f, MaxSensitivity = 2;

    public MusicStyle Style { get; init; }
    public MusicIntensity Intensity { get; init; } = MusicIntensity.Vibe;
    public string Palette { get; init; } = Core.Palette.AutoMix;
    public IReadOnlyList<RgbColor>? PaletteColors { get; init; }
    public float Sensitivity { get; init; } = 1;
    /// <summary>0 follows the music closely; 1 is slow and dreamy.</summary>
    public float Smoothness { get; init; } = 0.4f;
    public float Brightness { get; init; } = 1;
}

/// <summary>
/// Turns sound into lamp colors. All lights are one surface: what happens on the keys travels out to the light bar.
/// Bass, middle and high sounds each have their own color, and the colors move on when the song changes.
/// The result is only a request: it still goes through the limiter, which decides how fast a lamp may really change.
/// </summary>
public sealed class MusicVisualizer
{
    private const int Moments = 256;

    /// <summary>What sets the three intensities apart. Times in seconds.</summary>
    private sealed record Feel(float Floor, float Top, float Punch, float Attack, float Release, float Fall, float Travel, float Drift, float BeatShift, float Curve);
    private static readonly Feel[] Feels =
    [
        new(0.10f, 0.75f, 0.45f, 0.14f, 0.80f, 0.60f, 0.90f, 0.015f, 0, 1.0f),
        new(0.07f, 1.00f, 0.90f, 0.03f, 0.32f, 0.26f, 0.45f, 0.030f, 0.05f, 1.1f),
        new(0.05f, 1.00f, 1.00f, 0.01f, 0.20f, 0.22f, 0.30f, 0.050f, 0.14f, 1.25f),
    ];

    private readonly record struct Moment(double Time, float Bass, float Mid, float High, float Kick, float Hue);

    private readonly Vector2[] _position; // -1 to 1 from the middle of the laptop
    private readonly bool[] _isKeyboard;
    private readonly int[] _zone;      // 0 to 3 from left to right for the keyboard, otherwise -1
    private readonly float[] _travel;  // 0 at the middle keys to 1 at the front corners
    private readonly float[] _around;  // 0 to 1 clockwise round the edge
    private readonly int[] _spot;      // lights so close together that they act as one share a spot
    private readonly float[] _spark, _sparkHue;
    private readonly Func<SoundFrame> _sound;
    private readonly float[] _bands = new float[4], _low = [0, 0, 0, 0], _high = [0.3f, 0.3f, 0.3f, 0.3f];
    private readonly Moment[] _past = new Moment[Moments];
    private int _now;
    private float _energy, _left, _right, _drive, _build, _kick, _idle = 1, _hue, _hueGoal, _streak, _orbit, _sideHigh = 0.3f, _sideLow;
    private double _time, _kickAt = -10, _dropAt = -10, _mixedAt;
    private int _beats = -1, _hits = -1, _drops, _sections, _lastSpot, _step;
    private Palette _mix = Palette.Find("Synthwave"), _mixFrom = Palette.Find("Synthwave");
    private float _mixing = 1;

    public MusicVisualizer(IReadOnlyList<LampInfo> lamps, Func<SoundFrame> sound)
    {
        _sound = sound;
        float width = Math.Max(lamps.Max(l => l.Position.X), 0.001f), depth = Math.Max(lamps.Max(l => l.Position.Y), 0.001f);
        _position = lamps.Select(l => new Vector2(l.Position.X / width * 2 - 1, l.Position.Y / depth * 2 - 1)).ToArray();
        _isKeyboard = lamps.Select(l => l.Purposes.Contains("Control")).ToArray();
        var keys = lamps.Where(l => l.Purposes.Contains("Control")).OrderBy(l => l.Position.X).Select(l => l.Index).ToList();
        _zone = lamps.Select(l => keys.IndexOf(l.Index) is var k && k < 0 ? -1 : k * 4 / keys.Count).ToArray();
        var middle = keys.Count == 0 ? Vector2.Zero : new Vector2(keys.Average(k => _position[k].X), keys.Average(k => _position[k].Y));
        var far = _position.Select(p => Vector2.Distance(p, middle)).ToArray();
        float near = far.Min(), reach = Math.Max(far.Max() - near, 0.001f);
        _travel = far.Select(f => (f - near) / reach).ToArray();
        _around = _position.Select(p => Wrap(MathF.Atan2(p.Y, p.X) / MathF.Tau)).ToArray();
        _spot = new int[lamps.Count];
        var spots = new List<Vector2>();
        for (int i = 0; i < _spot.Length; i++)
        {
            int s = spots.FindIndex(p => Vector2.Distance(p, _position[i]) < 0.15f);
            if (s < 0) { s = spots.Count; spots.Add(_position[i]); }
            _spot[i] = s;
        }
        _spark = new float[spots.Count];
        _sparkHue = new float[spots.Count];
        Array.Fill(_past, new Moment(-1000, 0, 0, 0, 0, 0));
    }

    public MusicSettings Settings { get; set; } = new();

    /// <summary>The colors of the current song's cover, used by <see cref="Palette.AlbumArt"/>. Without them that choice works like Auto mix.</summary>
    public Palette? Cover { get; set; }

    private bool Mixes => Settings.PaletteColors is null && Settings.Palette is (Palette.AutoMix or Palette.AlbumArt);

    /// <summary>The colors in use now, for drawing: with Auto mix they change during a song.</summary>
    public Palette CurrentPalette => Mixes ? _mix : Palette.Find(Settings.Palette, Settings.PaletteColors);

    public void Render(double seconds, Span<RgbColor> output)
    {
        float dt = (float)Math.Clamp(seconds, 0, 0.1);
        var feel = Feels[(int)Settings.Intensity];
        Follow(_sound(), feel, dt);

        for (int i = 0; i < _position.Length; i++)
        {
            var (lab, level) = At(i, feel);
            // A drop floods everything, starting at the keys. A build-up holds the edge back first.
            level = Math.Max(level, Pulse(_time - _dropAt - _travel[i] * 0.35, 0.3f, 0.7f) * feel.Punch);
            level *= 1 - 0.55f * _build * _travel[i];
            level = feel.Floor + (feel.Top - feel.Floor) * MathF.Pow(Math.Clamp(level, 0, 1), feel.Curve);

            // Silence: a slow wave that takes about ten seconds to pass.
            float idle = 0.26f + 0.12f * MathF.Sin((float)(_time % 1000 * 0.6) + _position[i].X * 1.5f);
            if (_idle > 0.001f)
            {
                lab = ColorMath.MixLab(lab, Color(_hue + _position[i].X * 0.12f), _idle);
                level = float.Lerp(level, idle, _idle);
            }
            output[i] = ColorMath.FromLinear(ColorMath.Deepen(ColorMath.OklabToLinear(lab)) * MathF.Pow(level, 2.2f), Settings.Brightness);
        }
    }

    // Following the sound

    private void Follow(SoundFrame sound, Feel feel, float dt)
    {
        _time += dt;
        float slow = float.Lerp(0.6f, 1.6f, Settings.Smoothness);
        float attack = feel.Attack + 0.12f * Settings.Smoothness * Settings.Smoothness, release = feel.Release * slow;
        for (int b = 0; b < 4; b++) Ease(ref _bands[b], Stretch(sound.Band(b), ref _low[b], ref _high[b], dt), attack, release);
        // Both sides share one scale, so a sound on one side only stays on that side.
        Stretch(Math.Max(sound.Left, sound.Right), ref _sideLow, ref _sideHigh, dt);
        Ease(ref _left, Within(sound.Left, _sideLow, _sideHigh), attack, release);
        Ease(ref _right, Within(sound.Right, _sideLow, _sideHigh), attack, release);
        Ease(ref _energy, sound.Energy, 0.08f, release);
        Ease(ref _drive, sound.Drive, 0.15f, 0.8f);
        Ease(ref _build, sound.Build, 0.2f, 0.15f);
        _idle += ((sound.IsSilent ? 1 : 0) - _idle) * (1 - MathF.Exp(-dt / (sound.IsSilent ? 1.5f : 0.3f)));

        bool first = _beats < 0;
        if (!first && sound.Beats != _beats)
        {
            _kickAt = _time;
            _hueGoal += feel.BeatShift;
            _orbit += 0.05f * feel.Punch;
            if (Settings.Style == MusicStyle.Fireworks) { Launch(1); if (_drive > 0.6f) Launch(1); }
        }
        if (!first && sound.Hits != _hits) Launch(Settings.Style == MusicStyle.Fireworks ? 0.9f : 0.8f);
        if (!first && sound.Drops != _drops) { _dropAt = _time; _hueGoal += 0.34f; }
        if (!first && sound.Sections != _sections) _hueGoal += 0.2f;
        if (!first && (sound.Drops != _drops || sound.Sections != _sections) && _time - _mixedAt > 6 || _time - _mixedAt > 24) NextMix();
        if (Settings.Palette == Palette.AlbumArt && Cover is not null && Cover != _mix) (_mixFrom, _mix, _mixing) = (_mix, Cover, 0);
        (_beats, _hits, _drops, _sections) = (sound.Beats, sound.Hits, sound.Drops, sound.Sections);
        _kick = Pulse(_time - _kickAt, 0.16f, feel.Fall * slow) * feel.Punch * Math.Min(0.6f + 0.4f * Settings.Sensitivity, 1);

        _hueGoal += (feel.Drift * (1 + 2 * _energy * _drive) + 0.08f * _build) * dt;
        _hue += (_hueGoal - _hue) * (1 - MathF.Exp(-dt / 0.25f));
        if (_hueGoal > 64) (_hueGoal, _hue) = (_hueGoal - 64, _hue - 64);
        _mixing = Math.Min(_mixing + dt / 2.5f, 1);
        _streak += dt * (0.05f + 0.55f * _energy * _energy * feel.Punch);
        _orbit += dt * (0.10f + 0.35f * _drive * feel.Punch + 0.2f * _build);
        (_streak, _orbit) = (_streak % 64, _orbit % 64);
        for (int s = 0; s < _spark.Length; s++) _spark[s] *= MathF.Exp(-dt / (feel.Fall * slow * 2));

        _now = (_now + 1) % Moments;
        _past[_now] = new(_time, _bands[0], _bands[1], (_bands[2] + _bands[3]) / 2, _kick, _hue);

        void Ease(ref float value, float target, float up, float down)
        {
            target = Math.Min(target * Settings.Sensitivity, 1);
            value += (target - value) * (1 - MathF.Exp(-dt / (target > value ? up : down)));
        }
    }

    /// <summary>
    /// Loudly mastered music hardly ever gets quiet, so its raw levels barely move. This measures each level between
    /// its own recent low and high, which brings the movement back.
    /// </summary>
    private static float Stretch(float value, ref float low, ref float high, float dt)
    {
        low += (value - low) * (1 - MathF.Exp(-dt / (value < low ? 0.08f : 4)));
        high += (value - high) * (1 - MathF.Exp(-dt / (value > high ? 0.03f : 3)));
        return Within(value, low, high);
    }

    private static float Within(float value, float low, float high) =>
        0.3f * value + 0.7f * Math.Clamp((value - low) / Math.Max(high - low, 0.2f), 0, 1);

    /// <summary>Lights up one spot, never the same twice in a row.</summary>
    private void Launch(float strength)
    {
        _step++;
        int spot = (_lastSpot + 1 + (int)(Hash(_step) * (_spark.Length - 1))) % _spark.Length;
        _lastSpot = spot;
        _spark[spot] = Math.Max(_spark[spot], strength * Feels[(int)Settings.Intensity].Punch);
        _sparkHue[spot] = Settings.Style == MusicStyle.Fireworks ? Wrap(_step * 0.382f) : 2 / 3f; // steps that keep landing on a new color
    }

    /// <summary>Auto mix: on to a palette that shares a color with this one; bold ones for full parts, softer ones for quiet parts.</summary>
    private void NextMix()
    {
        _mixedAt = _time;
        if (!Mixes || Settings.Palette == Palette.AlbumArt && Cover is not null) return;
        string[] groups = _drive > 0.55f ? ["Neon", "Multi-color", "Warm", "Nature"] : ["Cool", "Nature", "Dark", "Warm"];
        var pool = Palette.BuiltIn.Where(p => p != _mix && p != _mixFrom && groups.Contains(p.Group)).ToList();
        var matching = pool.Where(p => p.GoesWith(_mix)).ToList();
        if (matching.Count > 1) pool = matching;
        (_mixFrom, _mixing) = (_mix, 0);
        _mix = pool[(int)(Hash(++_step + 31) * pool.Count) % pool.Count];
    }

    // Colors

    private Vector3 Color(float position)
    {
        if (!Mixes) return CurrentPalette.SampleLab(position);
        return _mixing >= 1 ? _mix.SampleLab(position) : ColorMath.MixLab(_mixFrom.SampleLab(position), _mix.SampleLab(position), _mixing);
    }

    /// <summary>Where a lamp is on the surface decides which moment it shows: the further out, the longer ago.</summary>
    private Moment Ago(double seconds)
    {
        double when = _time - seconds;
        for (int i = 0; i < Moments - 1; i++)
        {
            ref readonly var m = ref _past[(_now - i + Moments) % Moments];
            if (m.Time <= when) return m;
        }
        return default;
    }

    /// <summary>The color for a lamp, before brightness, and how far it is lit.</summary>
    private (Vector3 Lab, float Level) At(int i, Feel feel)
    {
        var at = _position[i];
        float travel = _travel[i];
        var then = Ago(travel * feel.Travel);
        float body = 0.35f + 0.65f * _drive; // a quiet part of the song stays darker than a full one
        float spark = _spark[_spot[i]];
        switch (Settings.Style)
        {
            case MusicStyle.Immersive:
            {
                // Bass rolls from the keys out to the light bar, the middle drifts sideways, high sounds sparkle on single spots.
                float bass = Any(then.Kick, 0.25f * then.Bass) * (0.8f + 0.2f * travel);
                float ridge = 0.5f + 0.5f * MathF.Sin(MathF.Tau * (at.X * 0.6f + at.Y * 0.3f - (float)(_time % 1000) * 0.2f));
                ridge *= ridge;
                float mid = then.Mid * (0.12f + 0.88f * ridge) * 0.95f;
                float high = Any(spark, _isKeyboard[i] ? 0.35f * then.High * (1 - ridge) : 0);
                return (Blend(then.Hue + 0.45f * at.X + 0.15f * at.Y, bass, mid, high), Any(bass, Any(mid * 0.9f, high)) * body);
            }
            case MusicStyle.Fireworks:
            {
                // Dark sky, single bursts, and a faint glow of the bass underneath.
                float glow = 0.42f * Any(then.Bass, then.Kick) * _drive;
                return (ColorMath.MixLab(Color(_hue), Color(_hue + _sparkHue[_spot[i]]), Math.Clamp(spark * 3, 0, 1)), Any(glow, spark) * (0.7f + 0.3f * _drive));
            }
            case MusicStyle.Orbit:
            {
                // Two lights chase each other round the edge; on the keys they pass from side to side.
                float place = _isKeyboard[i] ? 0.5f + at.X * 0.25f : _around[i];
                float a = Tail(_orbit - place), b = Tail(_orbit + 0.5f - place);
                float level = Math.Max(a, b * (0.35f + 0.65f * _drive));
                level *= 0.4f + 0.6f * Any(_energy * _drive, _kick);
                return (Color(_hue + (a >= b ? 0 : 0.5f)), Any(Any(level, 0.5f * spark), 0.35f * then.Kick * _drive));
            }
            case MusicStyle.Rise:
            {
                // A tide: from the front edge, over the keys, to the back.
                float up = _isKeyboard[i] ? 0.42f + 0.1f * Math.Abs(at.X) : at.Y > 0 ? 0 : 1;
                float tide = 1.25f * Any(_kick * 0.6f, (0.35f * _drive + 0.55f * _energy * _bands[0] + 0.7f * _build));
                float wet = Smooth((tide - up) / 0.35f + 0.55f);
                return (Color(_hue + up * 0.45f + 0.06f * at.X), wet * (0.5f + 0.5f * Any(_bands[1], _kick)) * (0.5f + 0.5f * _drive));
            }
            case MusicStyle.Spectrum:
                return _isKeyboard[i]
                    ? (Color(_hue + _zone[i] * 0.25f), _bands[_zone[i]] * (0.4f + 0.6f * _drive))
                    : (Color(_hue + (at.X < 0 ? 0 : 0.5f)), Any(then.Kick, 0.6f * then.Bass) * body);
            case MusicStyle.BassPulse:
                // The whole laptop throbs as one, and every beat brings the next color.
                return (Color(then.Hue + travel * 0.3f + at.X * 0.08f), Any(then.Kick, 0.5f * then.Bass) * body);
            case MusicStyle.Flow:
            {
                float along = at.X * 0.5f + at.Y * 0.18f;
                float crest = 0.5f + 0.5f * MathF.Sin(MathF.Tau * (along * 0.8f - _streak * 1.5f));
                return (Color(_hue + along * 0.7f - _streak), (0.2f + 0.8f * crest) * Any(0.9f * _energy, _kick * 0.6f) * (0.35f + 0.65f * _drive));
            }
            default:
            {
                // Like a level meter lying on its side: each side fills from the middle to the outer edge.
                float side = at.X < 0 ? _left : _right, outward = Math.Abs(at.X);
                float fill = Math.Clamp((side * 1.3f - outward) / 0.4f + 0.4f, 0, 1);
                return (Color(_hue + (at.X < 0 ? 0 : 0.5f) + outward * 0.15f), fill * (0.3f + 0.7f * side) * body);
            }
        }
    }

    /// <summary>Each part of the sound keeps its own color. The strongest wins most of the mix, so colors stay clean.</summary>
    private Vector3 Blend(float hue, float bass, float mid, float high)
    {
        float b = bass * bass + 0.001f, m = mid * mid, h = high * high * 1.5f;
        var two = ColorMath.MixLab(Color(hue), Color(hue + 1 / 3f), m / (b + m));
        return ColorMath.MixLab(two, Color(hue + 2 / 3f), h / (b + m + h));
    }

    private static float Any(float a, float b) => 1 - (1 - Math.Clamp(a, 0, 1)) * (1 - Math.Clamp(b, 0, 1));
    private static float Tail(float behind) { behind = Wrap(behind); return behind > 0.93f ? 1 - (1 - behind) / 0.07f * 1 : MathF.Exp(-behind / 0.25f); }
    private static float Wrap(float v) => v - MathF.Floor(v);
    private static float Smooth(float v) { v = Math.Clamp(v, 0, 1); return v * v * (3 - 2 * v); }

    /// <summary>Full at once, held for a moment so the lamps can get there, then falling away.</summary>
    private static float Pulse(double age, float hold, float fall) => age < 0 ? 0 : age < hold ? 1 : MathF.Exp(-(float)(age - hold) / fall);

    private static float Hash(int n)
    {
        uint h = unchecked((uint)n * 2654435761u);
        h ^= h >> 15; h = unchecked(h * 2246822519u); h ^= h >> 13;
        return h / (uint.MaxValue + 1f) * 0.99999f;
    }
}
