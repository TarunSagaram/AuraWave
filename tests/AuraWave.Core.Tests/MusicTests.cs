using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class MusicTests(Xunit.Abstractions.ITestOutputHelper log)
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
        var random = new ThreadLocal<Random>(() => new Random(1));
        return _ => ((float)(volume * (random.Value!.NextDouble() * 2 - 1)), (float)(volume * (random.Value!.NextDouble() * 2 - 1)));
    }

    private const int StepMs = 10;

    /// <summary>What the analyzer makes of a sound, every hundredth of a second.</summary>
    private static SoundFrame[] Hear(Sound sound, double seconds)
    {
        var analyzer = new SoundAnalyzer(Rate);
        const int frames = Rate / 1000 * StepMs;
        var buffer = new float[frames * 2];
        var heard = new SoundFrame[(int)(seconds * 1000 / StepMs)];
        long at = 0;
        for (int n = 0; n < heard.Length; n++)
        {
            for (int i = 0; i < frames; i++, at++) (buffer[2 * i], buffer[2 * i + 1]) = sound(at / (double)Rate);
            analyzer.Push(buffer);
            heard[n] = analyzer.Latest;
        }
        return heard;
    }

    private static readonly Lazy<SoundFrame[]> Song = new(() => Hear(TestSong.At, TestSong.End));
    private static readonly Lazy<SoundFrame[]> Hits = new(() => Hear(t => { var (l, r) = Tone(330, 0.12)(t); float k = Kick(60)(t).Left; return (l + k, r + k); }, 14));

    /// <summary>Plays what was heard through a style and the limiter, with sound and lights on the same clock.</summary>
    private static (SimulatedLampDevice Device, SoundFrame Last) Play(SoundFrame[] heard, MusicSettings settings, Action<MusicVisualizer, int>? each = null)
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        var now = SoundFrame.Silence;
        var music = new MusicVisualizer(device.Lamps, () => now) { Settings = settings };
        using var player = new EffectPlayer(device, Presets.All[0], time);
        player.PlayMusic(music);
        for (int n = 0; n < heard.Length; n++)
        {
            now = heard[n];
            each?.Invoke(music, n * StepMs);
            player.Tick();
            time.Advance(TimeSpan.FromMilliseconds(StepMs));
        }
        return (device, now);
    }

    private static (SimulatedLampDevice Device, SoundFrame Last) Play(Sound sound, MusicSettings settings, double seconds, Action<MusicVisualizer, int>? each = null) =>
        Play(Hear(sound, seconds), settings, each);

    /// <summary>From a drum hit until some light is visibly brighter (6% of full), in the middle of a run of hits.</summary>
    private static double Delay(MusicSettings settings)
    {
        const double gap = 1.0;
        var frames = Play(Hits.Value, settings).Device.Frames;
        var delays = new List<double>();
        for (double hit = 6; hit < 13; hit += gap)
        {
            var before = frames.Last(f => f.Time.TotalSeconds <= hit).Colors;
            var low = before.Select(c => c.Brightness).ToArray();
            foreach (var f in frames.Where(f => f.Time.TotalSeconds > hit && f.Time.TotalSeconds < hit + gap))
            {
                for (int i = 0; i < 16; i++) low[i] = Math.Min(low[i], f.Colors[i].Brightness);
                if (!Enumerable.Range(0, 16).Any(i => f.Colors[i].Brightness > low[i] + 15)) continue;
                delays.Add(f.Time.TotalSeconds - hit);
                break;
            }
        }
        return delays.Count == 0 ? double.NaN : delays.Order().ElementAt(delays.Count / 2) * 1000;
    }

    private static MusicFeel Feel(MusicSettings settings) =>
        MusicFeel.Measure(Play(Song.Value, settings).Device.Frames, Delay(settings));

    /// <summary>What made the first version feel flat, kept from coming back. Its numbers were: range 41-63%, breakdown 24-57%, 9 hues.</summary>
    [Theory, MemberData(nameof(Styles))]
    public void A_song_feels_alive(MusicStyle style)
    {
        foreach (var (intensity, feel) in Enum.GetValues<MusicIntensity>().AsParallel().AsOrdered().Select(i => (i, Feel(new MusicSettings { Style = style, Intensity = i }))).ToList())
        {
            log.WriteLine($"FEEL {style,-10} {intensity,-5} {feel}");
            if (intensity == MusicIntensity.Chill) continue; // calm on purpose
            Assert.True(feel.Range > 60, $"range {feel}");
            Assert.True(feel.Loud > feel.Quiet * 2.4, $"loud against quiet {feel}");
            Assert.True(feel.Hues >= 9, $"hues {feel}");
            Assert.True(feel.Vivid > 85, $"vivid {feel}");
            Assert.True(feel.DelayMs <= 110, $"delay {feel}");
        }
    }

    [Fact]
    public void The_shape_of_a_song_is_found()
    {
        var a = new SoundAnalyzer(Rate);
        var drops = new List<double>();
        var sections = new List<double>();
        SoundFrame last = SoundFrame.Silence, quiet = last, building = last, full = last;
        int beatsAtDrop = 0;
        for (long i = 0; i < TestSong.End * Rate; i++)
        {
            double t = i / (double)Rate;
            var (l, r) = TestSong.At(t);
            a.Push([l, r]);
            var f = a.Latest;
            if (f.Drops != last.Drops) drops.Add(t);
            if (f.Sections != last.Sections) sections.Add(t);
            if (t < TestSong.Breakdown + 5) quiet = f;
            if (t < TestSong.Drop - 1) building = f;
            if (t < TestSong.Drop + 2) beatsAtDrop = f.Beats;
            if (t < TestSong.Drop + 12) full = f;
            last = f;
        }
        Assert.InRange(Assert.Single(drops), TestSong.Drop, TestSong.Drop + 0.6);
        Assert.Contains(sections, s => Math.Abs(s - TestSong.Breakdown) < 1.5);
        Assert.True(quiet.Drive < 0.25f && full.Drive > 0.8f);
        Assert.True(quiet.Build < 0.1f && building.Build > 0.7f && full.Build < 0.1f);
        // Every kick in the loud part counts, even though the bass never stops.
        Assert.InRange(full.Beats - beatsAtDrop, 10 / TestSong.Beat * 0.9, 10 / TestSong.Beat * 1.1);
    }

    private static MusicSettings Harshest(MusicStyle style) => new() { Style = style, Intensity = MusicIntensity.Party, Palette = "White", Sensitivity = MusicSettings.MaxSensitivity, Smoothness = 0 };

    private static SoundFrame Analyze(Sound sound, double seconds = 3)
    {
        var analyzer = new SoundAnalyzer(Rate);
        for (long i = 0; i < seconds * Rate; i++) { var (l, r) = sound(i / (double)Rate); analyzer.Push([l, r]); }
        return analyzer.Latest;
    }

    private static readonly Lazy<SoundFrame[][]> HarshSounds = new(() =>
    {
        Sound gatedNoise = Noise(), gatedSquare = Square(100);
        Sound[] sounds =
        [
            Kick(120), Kick(180), Kick(300), Kick(600), Noise(), Square(50), Square(440), Square(2), Square(5),
            t => t * 5 % 1 < 0.5 ? gatedNoise(t) : (0, 0), // noise switched on and off 5 times a second
            t => t * 8 % 1 < 0.5 ? gatedSquare(t) : (0, 0),
            t => t * 6 % 1 < 0.5 ? (gatedSquare(t).Left, 0) : (0, gatedSquare(t).Right), // jumping between the sides
        ];
        return sounds.AsParallel().AsOrdered().Select(s => Hear(s, 12)).ToArray();
    });

    [Theory, MemberData(nameof(Styles))]
    public void No_sound_can_make_the_lights_flash(MusicStyle style)
    {
        Parallel.ForEach(HarshSounds.Value.SelectMany(s => Enum.GetValues<MusicIntensity>().Select(i => (Sound: s, Intensity: i))), x =>
        {
            // Black and white shows brightness flashes best; the widest palette shows flashes of single colors.
            FlashCheck.AssertNoFlashing(Play(x.Sound, Harshest(style) with { Intensity = x.Intensity }).Device);
            FlashCheck.AssertNoFlashing(Play(x.Sound, Harshest(style) with { Intensity = x.Intensity, Palette = "Full spectrum" }).Device);
        });
        foreach (string palette in new[] { "White", Palette.AutoMix })
            FlashCheck.AssertNoFlashing(Play(Song.Value, Harshest(style) with { Palette = palette }).Device);
    }

    [Theory, MemberData(nameof(Styles))]
    public void Beats_can_be_seen_and_lights_never_go_out(MusicStyle style)
    {
        var frames = Play(Kick(120), new() { Style = style, Palette = "White" }, 12).Device.Frames.Where(f => f.Time > TimeSpan.FromSeconds(3)).ToList();
        for (int lamp = 0; lamp < 16; lamp++)
            Assert.True(frames.Min(f => f.Colors[lamp].Brightness) > 5, $"lamp {lamp} goes out");
        Assert.True(frames.Max(f => f.Colors[0].Brightness) - frames.Min(f => f.Colors[0].Brightness) > 25, "the beat can't be seen");
    }

    [Fact]
    public void Switching_styles_during_loud_music_is_safe()
    {
        var (device, _) = Play(Kick(300), Harshest(MusicStyle.Spectrum), 30, (music, ms) =>
        {
            if (ms % 90 == 0) music.Settings = Harshest((MusicStyle)(ms / 90 % 8)) with { Palette = ms % 180 == 0 ? "Neon" : "Lava", Intensity = (MusicIntensity)(ms / 270 % 3) };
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
    public void A_steady_tone_has_no_beat()
    {
        var h = Hear(Tone(80), 20);
        Assert.True(h[^1].Beats <= 1, string.Join(" ", h.Select((f, i) => (f, i)).Where(x => x.i > 0 && x.f.Beats != h[x.i - 1].Beats).Select(x => x.i * StepMs)));
    }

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
        var (device, last) = Play(t => t < 5 ? Kick(120)(t) : (0, 0), Harshest(style), 30);
        Assert.True(last.IsSilent);
        var idle = device.Frames.Where(f => f.Time > TimeSpan.FromSeconds(16)).Select(f => f.Colors[0].Brightness).ToList();
        Assert.InRange(idle.Min(), 15, 255);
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
