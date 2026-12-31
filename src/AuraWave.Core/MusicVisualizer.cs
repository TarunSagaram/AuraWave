using System.Numerics;

namespace AuraWave.Core;

public enum MusicStyle { Spectrum, BassPulse, Flow, Stereo }

public sealed record MusicSettings
{
    public const float MinSensitivity = 0.5f, MaxSensitivity = 2;

    public MusicStyle Style { get; init; }
    public string Palette { get; init; } = "Synthwave";
    public IReadOnlyList<RgbColor>? PaletteColors { get; init; }
    public float Sensitivity { get; init; } = 1;
    /// <summary>0 follows the music closely; 1 is slow and dreamy.</summary>
    public float Smoothness { get; init; } = 0.4f;
    public float Brightness { get; init; } = 1;
}

/// <summary>
/// Turns sound levels into lamp colors. Every style is a steady glow that swells with the music and never switches
/// off, and in silence it settles into a slow idle glow. The result still goes through the limiter.
/// </summary>
public sealed class MusicVisualizer
{
    private const float Glow = 0.3f; // brightness between swells

    private readonly Vector2[] _position; // -1 to 1 from the middle of the laptop
    private readonly bool[] _isKeyboard;
    private readonly int[] _band; // which of the four bands a keyboard zone shows
    private readonly Func<SoundFrame> _sound;
    private readonly float[] _bands = new float[4];
    private float _energy, _left, _right, _drift, _idle = 1;
    private double _time, _beatAt = -10, _previousBeatAt = -10;
    private int _beats = -1;

    public MusicVisualizer(IReadOnlyList<LampInfo> lamps, Func<SoundFrame> sound)
    {
        _sound = sound;
        float width = Math.Max(lamps.Max(l => l.Position.X), 0.001f), depth = Math.Max(lamps.Max(l => l.Position.Y), 0.001f);
        _position = lamps.Select(l => new Vector2(l.Position.X / width * 2 - 1, l.Position.Y / depth * 2 - 1)).ToArray();
        _isKeyboard = lamps.Select(l => l.Purposes.Contains("Control")).ToArray();
        var keys = lamps.Where(l => l.Purposes.Contains("Control")).OrderBy(l => l.Position.X).Select(l => l.Index).ToList();
        _band = lamps.Select(l => Math.Max(keys.IndexOf(l.Index), 0) * 4 / Math.Max(keys.Count, 1)).ToArray();
    }

    public MusicSettings Settings { get; set; } = new();

    public void Render(double seconds, Span<RgbColor> output)
    {
        float dt = (float)Math.Clamp(seconds, 0, 0.1);
        var sound = _sound();
        Follow(sound, dt);

        var palette = Palette.Find(Settings.Palette, Settings.PaletteColors);
        for (int i = 0; i < _position.Length; i++)
        {
            var (hue, level) = At(i);
            // The idle glow: a slow wave that takes about ten seconds to pass.
            float x = _position[i].X;
            float idleLevel = 0.12f + 0.1f * MathF.Sin((float)(_time % 1000 * 0.6) + x * 1.5f);
            float shown = Glow + (1 - Glow) * float.Lerp(level, idleLevel, _idle);
            output[i] = ColorMath.FromLinear(palette.Sample(hue + _drift) * MathF.Pow(shown, 2.2f), Settings.Brightness);
        }
    }

    private void Follow(SoundFrame sound, float dt)
    {
        _time += dt;
        float attack = float.Lerp(0.05f, 0.25f, Settings.Smoothness), release = float.Lerp(0.25f, 1.1f, Settings.Smoothness);
        for (int b = 0; b < 4; b++) Ease(ref _bands[b], sound.Band(b));
        Ease(ref _energy, sound.Energy);
        Ease(ref _left, sound.Left);
        Ease(ref _right, sound.Right);
        _idle += ((sound.IsSilent ? 1 : 0) - _idle) * (1 - MathF.Exp(-dt / (sound.IsSilent ? 1.5f : 0.4f)));

        if (_beats >= 0 && sound.Beats != _beats) (_previousBeatAt, _beatAt) = (_beatAt, _time);
        _beats = sound.Beats;

        float speed = 0.015f + (Settings.Style == MusicStyle.Flow ? 0.28f * _energy * _energy : 0.03f * _energy);
        _drift = (_drift + speed * dt) % 1;

        void Ease(ref float value, float target)
        {
            target = Math.Min(target * Settings.Sensitivity, 1);
            value += (target - value) * (1 - MathF.Exp(-dt / (target > value ? attack : release)));
        }
    }

    /// <summary>Where on the palette a lamp is, and how far it has swelled.</summary>
    private (float Hue, float Level) At(int i)
    {
        var at = _position[i];
        switch (Settings.Style)
        {
            case MusicStyle.Spectrum:
                return _isKeyboard[i] ? (_band[i] * 0.2f, _bands[_band[i]]) : (at.X < 0 ? 0 : 0.6f, _bands[0]);
            case MusicStyle.BassPulse:
                float distance = Math.Min(at.Length() / 1.42f, 1);
                float pulse = Math.Max(Swell(_time - _beatAt - distance * 0.2), Swell(_time - _previousBeatAt - distance * 0.2));
                return (distance * 0.45f, Math.Min(pulse * Math.Min(0.6f + 0.4f * Settings.Sensitivity, 1) + 0.25f * _bands[0], 1));
            case MusicStyle.Flow:
                return (at.X * 0.3f + at.Y * 0.1f, 0.15f + 0.85f * _energy);
            default:
                // Like a level meter lying on its side: each side fills from the middle to the outer edge.
                float side = at.X < 0 ? _left : _right, outward = Math.Abs(at.X);
                float fill = Math.Clamp((side * 1.35f - outward) / 0.45f + 0.35f, 0, 1);
                return (0.1f + outward * 0.4f, fill * (0.3f + 0.7f * side));
        }
    }

    /// <summary>One beat: up in about 0.15 seconds, then a longer fall.</summary>
    private float Swell(double age)
    {
        if (age <= 0) return 0;
        const float rise = 0.15f;
        float t = (float)age;
        return t < rise ? 0.5f - 0.5f * MathF.Cos(MathF.PI * t / rise) : MathF.Exp(-(t - rise) / float.Lerp(0.22f, 0.7f, Settings.Smoothness));
    }
}
