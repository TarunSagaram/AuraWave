using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class MusicTests
{
    private const int Rate = 48000;
    private delegate (float Left, float Right) Sound(double t);

    public static TheoryData<MusicStyle> Styles => new(Enum.GetValues<MusicStyle>());

    private static (float, float) Both(double v) => ((float)v, (float)v);
    private static Sound Tone(double hz, double volume = 0.5) => t => Both(volume * Math.Sin(Math.Tau * hz * t));
    private static Sound Kick(double bpm, double volume = 0.8) => t =>
    {
        double since = t % (60 / bpm);
        return Both(volume * Math.Exp(-since / 0.06) * Math.Sin(Math.Tau * 60 * since));
    };
    private static Sound Square(double hz) => t => Both(t * hz % 1 < 0.5 ? 1 : -1);
    private static Sound Noise(double volume = 1)
    {
        var random = new Random(1);
        return _ => ((float)(volume * (random.NextDouble() * 2 - 1)), (float)(volume * (random.NextDouble() * 2 - 1)));
    }

    /// <summary>Plays a sound through the analyzer, a style and the limiter, with sound and lights on the same clock.</summary>
    private static (SimulatedLampDevice Device, SoundAnalyzer Analyzer) Play(Sound sound, MusicSettings settings, double seconds, Action<MusicVisualizer, int>? each = null)
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        var analyzer = new SoundAnalyzer(Rate);
        var music = new MusicVisualizer(device.Lamps, () => analyzer.Latest) { Settings = settings };
        using var player = new EffectPlayer(device, Presets.All[0], time);
        player.PlayMusic(music);
        const int stepMs = 10, frames = Rate / 1000 * stepMs;
        var buffer = new float[frames * 2];
        long at = 0;
        for (int ms = 0; ms < seconds * 1000; ms += stepMs)
        {
            for (int i = 0; i < frames; i++, at++) (buffer[2 * i], buffer[2 * i + 1]) = sound(at / (double)Rate);
            analyzer.Push(buffer);
            each?.Invoke(music, ms);
            player.Tick();
            time.Advance(TimeSpan.FromMilliseconds(stepMs));
        }
        return (device, analyzer);
    }

    private static MusicSettings Harshest(MusicStyle style) => new() { Style = style, Palette = "White", Sensitivity = MusicSettings.MaxSensitivity, Smoothness = 0 };

    private static SoundFrame Analyze(Sound sound, double seconds = 3)
    {
        var analyzer = new SoundAnalyzer(Rate);
        for (long i = 0; i < seconds * Rate; i++) { var (l, r) = sound(i / (double)Rate); analyzer.Push([l, r]); }
        return analyzer.Latest;
    }

    [Theory, MemberData(nameof(Styles))]
    public void No_sound_can_make_the_lights_flash(MusicStyle style)
    {
        Sound gatedNoise = Noise(), gatedSquare = Square(100);
        Sound[] sounds =
        [
            Kick(120), Kick(180), Kick(300), Kick(600), Noise(), Square(50), Square(440), Square(2), Square(5),
            t => t * 5 % 1 < 0.5 ? gatedNoise(t) : (0, 0), // noise switched on and off 5 times a second
            t => t * 8 % 1 < 0.5 ? gatedSquare(t) : (0, 0),
            t => t * 6 % 1 < 0.5 ? (gatedSquare(t).Left, 0) : (0, gatedSquare(t).Right), // jumping between the sides
        ];
        foreach (var sound in sounds) FlashCheck.AssertNoFlashing(Play(sound, Harshest(style), 12).Device);
    }

    [Theory, MemberData(nameof(Styles))]
    public void Lights_swell_above_a_glow_and_never_go_out(MusicStyle style)
    {
        var frames = Play(Kick(120), Harshest(style), 12).Device.Frames.Where(f => f.Time > TimeSpan.FromSeconds(3)).ToList();
        for (int lamp = 0; lamp < 16; lamp++)
            Assert.True(frames.Min(f => f.Colors[lamp].Brightness) > 40, $"lamp {lamp} nearly goes out");
        Assert.True(frames.Max(f => f.Colors[0].Brightness) - frames.Min(f => f.Colors[0].Brightness) > 25, "the beat can't be seen");
    }

    [Fact]
    public void Switching_styles_during_loud_music_is_safe()
    {
        var (device, _) = Play(Kick(300), Harshest(MusicStyle.Spectrum), 30, (music, ms) =>
        {
            if (ms % 90 == 0) music.Settings = Harshest((MusicStyle)(ms / 90 % 4)) with { Palette = ms % 180 == 0 ? "Neon" : "Lava" };
        });
        FlashCheck.AssertNoFlashing(device);
    }

    [Theory]
    [InlineData(80, 0), InlineData(400, 1), InlineData(2000, 2), InlineData(8000, 3)]
    public void Each_pitch_range_reaches_its_own_band(double hz, int band)
    {
        var frame = Analyze(Tone(hz));
        for (int b = 0; b < 4; b++)
            if (b == band) Assert.True(frame.Band(b) > 0.9f);
            else Assert.True(frame.Band(b) < 0.2f, $"band {b} is {frame.Band(b)}");
    }

    [Fact]
    public void Quiet_and_loud_music_look_the_same()
    {
        SoundFrame quiet = Analyze(Tone(80, 0.003)), loud = Analyze(Tone(80, 1));
        Assert.False(quiet.IsSilent);
        Assert.InRange(quiet.Bass, loud.Bass - 0.05f, loud.Bass + 0.05f);
        Assert.InRange(quiet.Energy, loud.Energy - 0.05f, loud.Energy + 0.05f);
    }

    [Theory]
    [InlineData(90, 1), InlineData(120, 1), InlineData(170, 1), InlineData(300, 0.5)]
    public void Beats_are_counted(double bpm, double share)
    {
        double expected = bpm / 60 * 20 * share;
        Assert.InRange(Analyze(Kick(bpm), 20).Beats, expected * 0.85, expected * 1.1);
    }

    [Fact]
    public void A_steady_tone_has_no_beat() => Assert.InRange(Analyze(Tone(80), 20).Beats, 0, 1);

    [Fact]
    public void Left_and_right_are_told_apart()
    {
        var frame = Analyze(t => (Tone(300)(t).Left, 0));
        Assert.True(frame.Left > 0.9f && frame.Right < 0.05f);

        var colors = Play(t => (Tone(300)(t).Left, 0), Harshest(MusicStyle.Stereo), 6).Device.Current;
        Assert.True(colors[0].Brightness > colors[3].Brightness + 40); // keyboard
        Assert.True(colors[11].Brightness > colors[10].Brightness + 40); // light bar
    }

    [Theory, MemberData(nameof(Styles))]
    public void Silence_settles_into_a_slow_glow(MusicStyle style)
    {
        var (device, analyzer) = Play(t => t < 5 ? Kick(120)(t) : (0, 0), Harshest(style), 30);
        Assert.True(analyzer.Latest.IsSilent);
        var idle = device.Frames.Where(f => f.Time > TimeSpan.FromSeconds(16)).Select(f => f.Colors[0].Brightness).ToList();
        Assert.InRange(idle.Min(), 40, 255);
        Assert.InRange(idle.Max(), idle.Min() + 5, 150);
        Assert.All(idle.Zip(idle.Skip(1)), p => Assert.InRange(Math.Abs(p.Second - p.First), 0, 6));
    }

    [Fact]
    public void Broken_samples_and_odd_packet_sizes_are_harmless()
    {
        var analyzer = new SoundAnalyzer(Rate);
        analyzer.Push([]);
        analyzer.Push([0.5f]);
        for (int i = 0; i < 20000; i++) analyzer.Push([float.NaN, float.PositiveInfinity, 1e30f, -1e30f, 0.1f]);
        var f = analyzer.Latest;
        Assert.All(new[] { f.Bass, f.LowMid, f.HighMid, f.Treble, f.Energy, f.Left, f.Right }.Concat(f.Spectrum), v => Assert.InRange(v, 0, 1));
    }

    [Fact]
    public void Going_back_to_a_preset_is_safe()
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        using var player = new EffectPlayer(device, Presets.All[0], time);
        var music = new MusicVisualizer(device.Lamps, () => SoundFrame.Silence);
        for (int ms = 0; ms < 30_000; ms += 11)
        {
            if (ms % 121 == 0) { if (ms % 242 == 0) player.PlayMusic(music); else player.Play(Presets.All[11], crossfade: false); }
            player.Tick();
            time.Advance(TimeSpan.FromMilliseconds(11));
        }
        FlashCheck.AssertNoFlashing(device);
    }
}
