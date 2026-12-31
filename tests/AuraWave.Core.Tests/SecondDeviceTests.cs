using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class SecondDeviceTests
{
    private static readonly RgbColor Red = new(255, 0, 0);

    /// <summary>Plays on a laptop and a keyboard together, with a clock that moves 11 ms at a time.</summary>
    private static (SimulatedLampDevice Laptop, SimulatedLampDevice Keyboard) Play(Profile start, double seconds, Action<SyncedPlayer, int>? each = null, Func<int, SoundFrame>? sound = null)
    {
        var time = new FakeTimeProvider();
        var laptop = new SimulatedLampDevice(time: time);
        var keyboard = SimulatedLampDevice.Keyboard(KeyboardLayout.Compact75, time: time);
        int ms = 0;
        using var player = new SyncedPlayer([laptop, keyboard], start, () => sound?.Invoke(ms) ?? SoundFrame.Silence, time);
        for (; ms < seconds * 1000; ms += 11)
        {
            each?.Invoke(player, ms);
            player.Tick();
            time.Advance(TimeSpan.FromMilliseconds(11));
        }
        return (laptop, keyboard);
    }

    /// <summary>Harsh on purpose: everything jumps between silent and full several times a second.</summary>
    private static SoundFrame Harsh(int ms)
    {
        float on = ms / 60 % 2;
        return SoundFrame.Silence with { IsSilent = false, Drive = 1, Bass = on, LowMid = 1 - on, HighMid = on, Treble = 1 - on, Energy = on, Left = on, Right = 1 - on, Beats = ms / 120, Hits = ms / 60, Drops = ms / 5000, Sections = ms / 3000 };
    }

    [Fact]
    public void The_keyboard_has_80_keys_that_do_not_overlap()
    {
        var layout = KeyboardLayout.Compact75;
        Assert.Equal(82, layout.Keys.Count);
        Assert.Equal(82, layout.Keys.Select(k => k.Name).Distinct().Count());
        foreach (var row in layout.Keys.GroupBy(k => k.Y))
        {
            var keys = row.OrderBy(k => k.X).ToList();
            for (int i = 1; i < keys.Count; i++) Assert.True(keys[i].X >= keys[i - 1].X + keys[i - 1].Width, keys[i].Name);
            Assert.InRange(keys[^1].X + keys[^1].Width, 15, layout.Width);
        }
        var lamps = layout.ToLamps();
        Assert.Equal(Enumerable.Range(0, 82), lamps.Select(l => l.Index));
        Assert.Equal([0, 1, 2, 3], lamps.Select(l => l.Follows!.Value).Distinct().Order());
    }

    [Fact]
    public void Every_preset_is_safe_and_lights_every_key() => Parallel.ForEach(Presets.All, preset =>
    {
        var (_, keyboard) = Play(preset with { Speed = Profile.MaxSpeed, Softness = 0 }, 60);
        FlashCheck.AssertNoFlashing(keyboard);
        for (int key = 0; key < 82; key++) Assert.True(keyboard.Frames.Max(f => f.Colors[key].Brightness) > 15, $"{preset.Name}, key {key}");
    });

    [Fact]
    public void Harsh_music_never_makes_a_key_flash() => Parallel.ForEach(
        from style in Enum.GetValues<MusicStyle>() from intensity in Enum.GetValues<MusicIntensity>() select (style, intensity), c =>
    {
        var (laptop, keyboard) = Play(Presets.All[0], 20, (p, ms) =>
        {
            if (ms != 0) return;
            p.MusicSettings = new() { Style = c.style, Intensity = c.intensity, Sensitivity = MusicSettings.MaxSensitivity, Smoothness = 0 };
            p.PlayMusic();
        }, Harsh);
        FlashCheck.AssertNoFlashing(laptop);
        FlashCheck.AssertNoFlashing(keyboard);
        Assert.Contains(keyboard.Frames, f => f.Colors.Any(x => x.Brightness > 60));
    });

    [Fact]
    public void Switching_wildly_never_makes_a_key_flash()
    {
        var (_, keyboard) = Play(Presets.All[0], 30, (p, ms) =>
        {
            bool odd = ms / 55 % 2 == 1;
            p.Play(new Profile("x", [new(EffectKind.Solid) { Colors = [odd ? RgbColor.White : RgbColor.Black] }]), crossfade: false);
        });
        FlashCheck.AssertNoFlashing(keyboard);
    }

    [Fact]
    public void Each_device_is_updated_at_its_own_speed()
    {
        var (laptop, keyboard) = Play(Presets.All[0], 10);
        static double Shortest(SimulatedLampDevice d) => d.Frames.Zip(d.Frames.Skip(1), (a, b) => (b.Time - a.Time).TotalMilliseconds).Min();
        Assert.InRange(Shortest(laptop), 33, 49);
        Assert.InRange(Shortest(keyboard), 50, 70);
    }

    [Fact]
    public void Both_devices_show_the_same_color_at_the_same_time()
    {
        var cycle = new Profile("x", [new(EffectKind.Cycle) { Colors = [Red, new(0, 0, 255)], Speed = 0.1f }]) { Softness = 0 };
        var time = new FakeTimeProvider();
        using var player = new SyncedPlayer([new SimulatedLampDevice(time: time), SimulatedLampDevice.Keyboard(KeyboardLayout.Compact75, time: time)], cycle, () => SoundFrame.Silence, time);
        for (int i = 0; i < 2000; i++)
        {
            player.Tick();
            Assert.Equal(player.Requested(0)[0], player.Requested(1)[40]);
            time.Advance(TimeSpan.FromMilliseconds(11));
        }
    }

    [Fact]
    public void The_laptop_is_not_changed_by_a_second_device()
    {
        var time = new FakeTimeProvider();
        var alone = new SimulatedLampDevice(time: time);
        using var player = new EffectPlayer(alone, Presets.All[3], time);
        for (int ms = 0; ms < 20_000; ms += 11) { player.Tick(); time.Advance(TimeSpan.FromMilliseconds(11)); }
        var together = Play(Presets.All[3], 20).Laptop;
        Assert.Equal(alone.Frames.Count, together.Frames.Count);
        for (int i = 0; i < alone.Frames.Count; i++) Assert.Equal(alone.Frames[i].Colors, together.Frames[i].Colors);
    }

    [Fact]
    public void A_layer_for_one_laptop_zone_lights_the_same_part_of_the_keyboard()
    {
        var lamps = KeyboardLayout.Compact75.ToLamps();
        var colors = new RgbColor[82];
        new EffectEngine(lamps).Render(new Profile("x", [new(EffectKind.Solid) { Colors = [Red], Lamps = [0, 9] }]) { Softness = 0 }, 0, colors);
        Assert.All(lamps, l => Assert.Equal(l.Follows == 0 ? Red : RgbColor.Black, colors[l.Index]));
        new EffectEngine(lamps).Render(new Profile("x", [new(EffectKind.Solid) { Colors = [Red], Region = LampRegion.Edge }]) { Softness = 0 }, 0, colors);
        Assert.All(colors, c => Assert.Equal(RgbColor.Black, c));
    }
}
