using System.Numerics;

namespace AuraWave.Core;

public enum MusicStyle { Immersive, Fireworks, Orbit, Rise, Spectrum, BassPulse, Flow, Stereo, KeyBars, Rain, Shockwave, Waterfall }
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
    private const int Moments = 256, Notes = 16, Drops = 24, Shocks = 4;

    /// <summary>What sets the three intensities apart. Times in seconds.</summary>
    private sealed record Feel(float Floor, float Top, float Punch, float Attack, float Release, float Fall, float Travel, float Drift, float BeatShift, float Curve);
    private static readonly Feel[] Feels =
    [
        new(0.10f, 0.75f, 0.45f, 0.14f, 0.80f, 0.60f, 0.90f, 0.015f, 0, 1.0f),
        new(0.07f, 1.00f, 0.90f, 0.03f, 0.32f, 0.26f, 0.45f, 0.030f, 0.05f, 1.1f),
        new(0.05f, 1.00f, 1.00f, 0.01f, 0.20f, 0.22f, 0.30f, 0.050f, 0.14f, 1.25f),
    ];

    private readonly record struct Moment(double Time, float Bass, float Mid, float High, float Kick, float Hue);

    private readonly record struct Drop(double Time, float X, float Hue, float Strength);
    private readonly record struct Shock(double Time, float X, float Hue);

    private readonly IReadOnlyList<LampInfo> _lamps;
    private readonly bool _grid; // a light under every key, so there are rows to draw on
    private readonly Vector2[] _position; // -1 to 1 from the middle of the picture
    private readonly Vector2[] _flat;     // from where movements start, the same scale both ways, 1 at the furthest light
    private readonly float[] _column;     // 0 to 1 from the left to the right of this device
    private readonly float[] _row;        // 0 at the front keys to 1 at the back keys
    private readonly float[] _up;         // 0 at the front of the picture to 1 at the back
    private float _dropWidth;
    private readonly bool[] _isKeyboard;
    private readonly int[] _zone;      // 0 to 3 from left to right for the keyboard, otherwise -1
    private readonly float[] _travel;  // 0 at the middle keys to 1 at the front corners
    private readonly float[] _around;  // 0 to 1 clockwise round the edge
    private readonly int[] _spot;      // lights so close together that they act as one share a spot
    private readonly float[] _spark, _sparkHue;
    private readonly Func<SoundFrame> _sound;
    private readonly float[] _bands = new float[4], _low = [0, 0, 0, 0], _high = [0.3f, 0.3f, 0.3f, 0.3f];
    private readonly Moment[] _past = new Moment[Moments];
    private readonly float[,] _pastNotes = new float[Moments, Notes];
    private readonly float[] _notes = new float[Notes], _peaks = new float[Notes], _noteLow = new float[Notes], _noteHigh = new float[Notes];
    private readonly Drop[] _rain = new Drop[Drops];
    private readonly Shock[] _shocks = new Shock[Shocks];
    private int _nextDrop, _nextShock;
    private float _drizzle;
    private int _now;
    private float _energy, _left, _right, _drive, _build, _kick, _idle = 1, _hue, _hueGoal, _streak, _orbit, _sideHigh = 0.3f, _sideLow;
    private double _time, _kickAt = -10, _dropAt = -10, _mixedAt;
    private int _beats = -1, _hits = -1, _drops, _sections, _lastSpot, _step;
    private Palette _mix = Palette.Find("Synthwave"), _mixFrom = Palette.Find("Synthwave");
    private float _mixing = 1;

    public MusicVisualizer(IReadOnlyList<LampInfo> lamps, Func<SoundFrame> sound)
    {
        (_sound, _lamps) = (sound, lamps);
        _grid = lamps.Count(l => l.Key is not null) > 8;
        float width = Math.Max(lamps.Max(l => l.Position.X), 0.001f), depth = Math.Max(lamps.Max(l => l.Position.Y), 0.001f);
        _position = lamps.Select(l => new Vector2(l.Position.X / width * 2 - 1, l.Position.Y / depth * 2 - 1)).ToArray();
        _isKeyboard = lamps.Select(l => l.Purposes.Contains("Control")).ToArray();
        var keys = lamps.Where(l => l.Purposes.Contains("Control")).OrderBy(l => l.Position.X).Select(l => l.Index).ToList();
        _zone = lamps.Select(l => keys.IndexOf(l.Index) is var k && k < 0 ? -1 : k * 4 / keys.Count).ToArray();
        float left = lamps.Min(l => l.Position.X), right = Math.Max(lamps.Max(l => l.Position.X), left + 0.001f);
        _column = lamps.Select(l => (l.Position.X - left) / (right - left)).ToArray();
        float back = keys.Count == 0 ? 0 : keys.Min(k => lamps[k].Position.Y), front = keys.Count == 0 ? 1 : Math.Max(keys.Max(k => lamps[k].Position.Y), back + 0.001f);
        _row = lamps.Select(l => Math.Clamp((front - l.Position.Y) / (front - back), 0, 1)).ToArray();
        (_flat, _travel, _up, _around) = (new Vector2[lamps.Count], new float[lamps.Count], new float[lamps.Count], new float[lamps.Count]);
        Use(null);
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
        Array.Fill(_rain, new Drop(-1000, 0, 0, 0));
        Array.Fill(_shocks, new Shock(-1000, 0, 0));
        Array.Fill(_noteHigh, 0.3f);
    }

    /// <summary>Gives the lamps their place in a larger picture, or their own picture with null.</summary>
    public void Use(Surface? surface)
    {
        var at = _lamps.Select(l => new Vector2(l.Position.X, l.Position.Y)).ToArray();
        float width = Math.Max(at.Max(p => p.X), 0.001f), depth = Math.Max(at.Max(p => p.Y), 0.001f);
        var keys = Enumerable.Range(0, at.Length).Where(i => _isKeyboard[i]).ToList();
        _dropWidth = (_grid ? 0.046f : 0.14f) * (surface is null ? 1 : width / surface.Size.X);
        if (surface is not null)
        {
            for (int i = 0; i < at.Length; i++)
            {
                var place = surface.Offset + at[i];
                _position[i] = place / surface.Size * 2 - Vector2.One;
                _flat[i] = (place - surface.Origin) / surface.Reach;
                _travel[i] = Math.Min(_flat[i].Length(), 1);
                _up[i] = (1 - _position[i].Y) / 2;
            }
        }
        else
        {
            for (int i = 0; i < at.Length; i++) _position[i] = new(at[i].X / width * 2 - 1, at[i].Y / depth * 2 - 1);
            var middle = keys.Count == 0 ? Vector2.Zero : new Vector2(keys.Average(k => _position[k].X), keys.Average(k => _position[k].Y));
            var far = _position.Select(p => Vector2.Distance(p, middle)).ToArray();
            float near = far.Min(), reach = Math.Max(far.Max() - near, 0.001f);
            var origin = keys.Count == 0 ? new Vector2(width, depth) / 2 : new Vector2(keys.Average(k => at[k].X), keys.Average(k => at[k].Y));
            float real = Math.Max(at.Max(p => Vector2.Distance(p, origin)), 0.001f);
            for (int i = 0; i < at.Length; i++)
            {
                _travel[i] = (far[i] - near) / reach;
                _flat[i] = (at[i] - origin) / real;
                _up[i] = _grid ? _row[i] : _isKeyboard[i] ? 0.42f + 0.1f * Math.Abs(_position[i].X) : _position[i].Y > 0 ? 0 : 1;
            }
        }
        for (int i = 0; i < at.Length; i++) _around[i] = Wrap(MathF.Atan2(_position[i].Y, _position[i].X) / MathF.Tau);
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
        for (int n = 0; n < Notes; n++)
        {
            float top = 0;
            const int each = SoundAnalyzer.SpectrumBars / Notes;
            for (int k = 0; k < each; k++) top = Math.Max(top, sound.Spectrum[n * each + k]);
            Ease(ref _notes[n], sound.IsSilent ? 0 : Stretch(top, ref _noteLow[n], ref _noteHigh[n], dt), attack, release);
            _peaks[n] = Math.Max(_notes[n], _peaks[n] - dt * 0.55f);
        }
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
            if (Settings.Style == MusicStyle.Rain) { Fall(1); Fall(0.9f); }
            if (Settings.Style == MusicStyle.Shockwave) _shocks[_nextShock++ % Shocks] = new(_time, (Hash(++_step) - 0.5f) * 0.55f, Wrap(_step * 0.382f));
            if (Settings.Style == MusicStyle.Fireworks) { Launch(1); if (_drive > 0.6f) Launch(1); }
        }
        if (!first && sound.Hits != _hits) Launch(Settings.Style == MusicStyle.Fireworks ? 0.9f : 0.8f);
        if (Settings.Style == MusicStyle.Rain && !sound.IsSilent)
        {
            if (!first && sound.Hits != _hits) Fall(0.85f);
            _drizzle += dt * (1 + 9 * _energy * _drive);
            if (_drizzle >= 1) { _drizzle = 0; Fall(0.45f + 0.35f * _energy); }
        }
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
        for (int n = 0; n < Notes; n++) _pastNotes[_now, n] = Any(_notes[n], _kick * MathF.Exp(-n / 3f)); // drums come through at once, on the bass side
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

    /// <summary>Lets one drop of light fall from the back, in a random column.</summary>
    private void Fall(float strength) => _rain[_nextDrop++ % Drops] = new(_time, Hash(++_step), Wrap(_step * 0.382f) * 0.6f, strength * MathF.Pow(Feels[(int)Settings.Intensity].Punch, 0.3f));

    /// <summary>How loud the sounds at one column are, from bass on the left to treble on the right.</summary>
    private float Note(int moment, float column)
    {
        float x = column * (Notes - 1);
        int n = Math.Min((int)x, Notes - 2);
        return float.Lerp(_pastNotes[moment, n], _pastNotes[moment, n + 1], x - n);
    }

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

    private int MomentAgo(double seconds)
    {
        for (int i = 0; i < Moments - 1; i++)
        {
            int m = (_now - i + Moments) % Moments;
            if (_past[m].Time <= _time - seconds) return m;
        }
        return _now;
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
                float up = _up[i];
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
            case MusicStyle.KeyBars:
            {
                // A bar for each column of keys, bass on the left. Beats run on to the laptop's edge.
                if (!_isKeyboard[i]) return (Color(_hue + 0.35f * _column[i]), Any(then.Kick, 0.5f * then.Bass) * body);
                float loud = Note(_now, _column[i]) * (0.4f + 0.6f * _drive), hue = _hue + 0.4f * _column[i];
                if (!_grid) return (Color(hue), loud);
                // The front row follows softly even when a sound is faint, so a bar never looks cut off.
                float lit = Smooth((loud * 1.2f - _row[i]) / 0.24f + 0.35f) * (0.75f + 0.25f * loud);
                float x = _column[i] * (Notes - 1);
                float peak = _peaks[(int)MathF.Round(x)] * (0.4f + 0.6f * _drive) * 1.05f - _row[i];
                float cap = peak > 0.08f ? 0.55f * MathF.Exp(-peak * peak / 0.012f) : 0;
                return (Color(hue + 0.38f * _row[i]), Math.Max(lit, cap));
            }
            case MusicStyle.Rain:
            {
                // Every sound is a drop that falls towards you, leaving a trail. Beats light up the clouds they fall from.
                float level = 0, hue = 0;
                foreach (var d in _rain)
                {
                    float beside = ((at.X + 1) / 2 - d.X) / _dropWidth;
                    if (beside is > 3 or < -3) continue;
                    float now = d.Strength * Pulse(_time - d.Time - (1 - _up[i]) * 1.5, 0.2f, 0.12f + feel.Fall) * MathF.Exp(-beside * beside);
                    if (now > level) (level, hue) = (now, d.Hue);
                }
                return (ColorMath.MixLab(Color(_hue), Color(_hue + hue), Math.Clamp(level * 3, 0, 1)), Any(level * (0.75f + 0.25f * _drive), (0.15f + 0.6f * _up[i] * _up[i]) * _kick * (0.3f + 0.7f * _drive)));
            }
            case MusicStyle.Shockwave:
            {
                // Every beat sends a ring of light out over the keys and on to everything else.
                float level = 0, hue = 0;
                foreach (var s in _shocks)
                {
                    float away = Vector2.Distance(_flat[i], new(s.X, 0));
                    float now = Pulse(_time - s.Time - Math.Max(away - 0.12f, 0) * 1.1, 0.14f, 0.2f) * (1 - 0.15f * Math.Min(away, 1)) * feel.Punch;
                    if (now > level) (level, hue) = (now, s.Hue);
                }
                float murmur = 0.35f * _bands[1] * (0.5f + 0.5f * MathF.Sin(at.X * 3 + (float)(_time % 1000)));
                return (ColorMath.MixLab(Color(_hue), Color(_hue + hue), Math.Clamp(level * 3, 0, 1)), Any(level, murmur) * body);
            }
            case MusicStyle.Waterfall:
            {
                // The sound of now is at the front; what was just heard moves away towards the back.
                int when = MomentAgo(_up[i] * 1.5);
                float loud = Note(when, _column[i]);
                return (Color(_past[when].Hue + 0.35f * _column[i] + 0.25f * loud), (1.6f * loud - 0.1f) * (1 - 0.15f * _up[i]) * body);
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
