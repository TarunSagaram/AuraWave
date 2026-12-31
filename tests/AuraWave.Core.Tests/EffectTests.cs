using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class EffectTests
{
    public static TheoryData<string> PresetNames => new(Presets.All.Select(p => p.Name));

    private static Profile Preset(string name) => Presets.All.Single(p => p.Name == name);

    private static (SimulatedLampDevice Device, List<(TimeSpan Time, RgbColor[] Colors)> Requested) Play(
        Profile start, double seconds, Action<EffectPlayer, int>? each = null)
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        using var player = new EffectPlayer(device, start, time);
        var requested = new List<(TimeSpan, RgbColor[])>();
        for (int ms = 0; ms < seconds * 1000; ms += 11)
        {
            each?.Invoke(player, ms);
            player.Tick();
            requested.Add((TimeSpan.FromMilliseconds(ms), player.Requested.ToArray()));
            time.Advance(TimeSpan.FromMilliseconds(11));
        }
        return (device, requested);
    }

    [Fact]
    public void Presets_and_palettes_are_complete()
    {
        Assert.Equal(12, Presets.All.Select(p => p.Name).Distinct().Count());
        Assert.True(Palette.BuiltIn.Count >= 36);
        Assert.Equal(Palette.BuiltIn.Count, Palette.BuiltIn.Select(p => p.Name).Distinct().Count());
        Assert.All(Palette.BuiltIn, p => Assert.InRange(p.Colors.Count, 4, 6));
        Assert.All(Palette.Groups, g => Assert.True(Palette.BuiltIn.Count(p => p.Group == g) >= 5));
        Assert.All(Presets.All, p => Assert.Contains(Palette.BuiltIn, x => x.Name == p.Palette));
    }

    [Theory, MemberData(nameof(PresetNames))]
    public void Preset_is_safe_at_every_speed(string name)
    {
        foreach (float speed in new[] { Profile.MinSpeed, 1, Profile.MaxSpeed })
        {
            var (device, requested) = Play(Preset(name) with { Speed = speed, Softness = 0 }, 60);
            FlashCheck.AssertNoFlashing(device);
            FlashCheck.AssertNoFlashing(requested); // calm by design, not only because the limiter steps in
        }
    }

    [Theory, MemberData(nameof(PresetNames))]
    public void Preset_reaches_the_lamps_as_designed(string name)
    {
        // At normal speed the limiter should have nothing to correct once the opening fade is over.
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        using var player = new EffectPlayer(device, Preset(name), time);
        double worst = 0;
        for (int ms = 0; ms < 60_000; ms += 33)
        {
            player.Tick();
            if (ms > 2500)
                for (int i = 0; i < device.Lamps.Count; i++)
                    worst = Math.Max(worst, Math.Abs(player.Requested[i].Brightness - device.Current[i].Brightness));
            time.Advance(TimeSpan.FromMilliseconds(33));
        }
        Assert.InRange(worst, 0, 26); // 10%
    }

    [Theory, MemberData(nameof(PresetNames))]
    public void Every_lamp_lights_up_and_moving_presets_move(string name)
    {
        var (device, _) = Play(Preset(name), 20);
        for (int i = 0; i < device.Lamps.Count; i++)
            Assert.True(device.Frames.Max(f => f.Colors[i].Brightness) > 15, $"lamp {i} stays dark");
        int colors = device.Frames.Where(f => f.Time > TimeSpan.FromSeconds(3)).Select(f => f.Colors[0]).Distinct().Count();
        if (name == "Clean White") Assert.Equal(1, colors);
        else Assert.True(colors > 10);
    }

    [Fact]
    public void Switching_presets_quickly_is_safe()
    {
        var (device, _) = Play(Presets.All[0], 60, (player, ms) =>
        {
            if (ms % 110 == 0) player.Play(Presets.All[ms / 110 % 12], crossfade: ms % 220 == 0);
        });
        FlashCheck.AssertNoFlashing(device);
    }

    [Fact]
    public void A_deliberately_harsh_profile_is_still_safe()
    {
        var harsh = new Profile("Harsh", [
            new(EffectKind.Solid),
            new(EffectKind.Flicker) { Blend = BlendMode.Multiply, Speed = 2, Depth = 1, Scale = 8 },
            new(EffectKind.Wave) { Blend = BlendMode.Multiply, Speed = 2, Depth = 1, Scale = 8 }]) { Palette = "White", Speed = 2, Softness = 0 };
        FlashCheck.AssertNoFlashing(Play(harsh, 60).Device);
    }

    [Theory, MemberData(nameof(PresetNames))]
    public void Any_palette_recolors_any_preset(string name)
    {
        var engine = new EffectEngine(new SimulatedLampDevice().Lamps);
        var looks = new HashSet<string>();
        foreach (var palette in Palette.BuiltIn)
        {
            var colors = new RgbColor[engine.LampCount];
            engine.Render(Preset(name) with { Palette = palette.Name }, 3, colors);
            looks.Add(string.Join(",", colors));
        }
        Assert.Equal(name == "Clean White" ? Palette.BuiltIn.Select(p => p.Colors[0]).Distinct().Count() : Palette.BuiltIn.Count, looks.Count);
    }

    [Fact]
    public void Palettes_stay_vivid_between_their_colors()
    {
        foreach (var palette in Palette.BuiltIn.Where(p => p.Group != "Pastel"))
            for (int i = 0; i < 48; i++)
            {
                var c = palette.At(i / 48f);
                double top = Math.Max(c.R, Math.Max(c.G, c.B)), low = Math.Min(c.R, Math.Min(c.G, c.B));
                Assert.True(1 - low / top > 0.3, $"{palette.Name} is greyish at {i}: {c}");
            }
    }

    [Fact]
    public void Brightness_dims_and_softness_blends()
    {
        var engine = new EffectEngine(new SimulatedLampDevice().Lamps);
        var rainbow = Preset("Rainbow Flow") with { Softness = 0 };
        var full = new RgbColor[16]; var dim = new RgbColor[16]; var soft = new RgbColor[16];
        engine.Render(rainbow, 1, full);
        engine.Render(rainbow with { Brightness = 0.5f }, 1, dim);
        engine.Render(rainbow with { Softness = 1 }, 1, soft);
        for (int i = 0; i < 16; i++) Assert.InRange(dim[i].R, full[i].R / 2 - 1, full[i].R / 2 + 1);
        static int Difference(RgbColor a, RgbColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        Assert.True(Difference(soft[0], soft[3]) < Difference(full[0], full[3]));
    }

    [Theory, MemberData(nameof(PresetNames))]
    public void Profiles_survive_saving_and_loading(string name)
    {
        var copy = Profile.FromJson(Preset(name).ToJson());
        Assert.Equal(Preset(name).ToJson(), copy.ToJson());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[1,2]")]
    [InlineData("""{"name":"x","layers":[]}""")]
    [InlineData("""{"name":"x","layers":[null]}""")]
    [InlineData("""{"name":"x","layers":[{"effect":"explode"}]}""")]
    [InlineData("""{"name":"x","version":2,"layers":[{"effect":"solid"}]}""")]
    public void Bad_profile_files_are_refused(string json) => Assert.Throws<FormatException>(() => Profile.FromJson(json));

    [Fact]
    public void Out_of_range_values_in_a_file_are_pulled_back()
    {
        var p = Profile.FromJson("""{"name":"x","palette":"nope","speed":900,"brightness":50,"softness":-3,"layers":[{"effect":"flow","speed":500,"scale":1e9}]}""");
        Assert.Equal((Profile.MaxSpeed, 1f, 0f, "Aurora"), (p.Speed, p.Brightness, p.Softness, p.Palette));
        Assert.Equal((2f, 8f), (p.Layers[0].Speed, p.Layers[0].Scale));
    }
}
