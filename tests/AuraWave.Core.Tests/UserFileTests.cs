using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public sealed class UserFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "AuraWave-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly RgbColor Red = new(255, 0, 0), Blue = new(0, 0, 255);

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    private static UserFile Preset(params Layer[] layers) => new() { Preset = new("Mine", layers) };

    private static UserFile Rich() => Preset(
        new(EffectKind.Solid) { Colors = [Red, Blue], Lamps = [0, 3, 11], Brightness = 0.4f, Softness = 0.2f },
        new(EffectKind.Ripple) { Hidden = true, Blend = BlendMode.Add, Speed = 0.3f, Angle = 45 });

    private static RgbColor[] Render(double phase, params Layer[] layers)
    {
        var engine = new EffectEngine(new SimulatedLampDevice().Lamps);
        var colors = new RgbColor[engine.LampCount];
        engine.Render(new Profile("x", layers) { Softness = 0 }, phase, colors);
        return colors;
    }

    [Fact]
    public void Everything_survives_saving_and_loading()
    {
        UserFile[] items =
        [
            Rich(),
            new() { Music = new("Party", new() { Style = MusicStyle.Stereo, PaletteColors = [Red, Blue], Palette = "Own", Sensitivity = 1.5f }) },
            new() { Palette = new("Flag", [Red, RgbColor.White, Blue]) },
        ];
        var library = new UserLibrary(_folder);
        foreach (var i in items) library.Save(i);

        var again = new UserLibrary(_folder);
        Assert.Equal(0, again.Skipped);
        foreach (var i in items) Assert.Equal(i.ToJson(), again.Items.Single(x => x.Id == i.Id).ToJson());
    }

    [Fact]
    public void Saving_again_replaces_and_deleting_can_be_undone()
    {
        var library = new UserLibrary(_folder);
        var item = Rich();
        library.Save(item);
        library.Save(item.Renamed("Rain"));
        Assert.Equal("Rain", Assert.Single(library.Items).Name);
        library.Delete(item.Id);
        Assert.Empty(new UserLibrary(_folder).Items);
        library.Save(item); // undo
        Assert.Single(new UserLibrary(_folder).Items);
    }

    [Fact]
    public void Export_then_import_makes_a_separate_copy()
    {
        var library = new UserLibrary(_folder);
        var item = Rich();
        library.Save(item);
        string path = Path.Combine(_folder, "elsewhere", "shared.aurawave");
        UserLibrary.Export(item, path);
        var copy = library.Import(path);
        Assert.NotEqual(item.Id, copy.Id);
        Assert.Equal(item.ToJson(), copy.ToJson());
        Assert.Equal("Mine 2", library.FreeName("Mine"));
        Assert.Equal("Mine 2", library.FreeName("Mine 2"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"auraWave":2,"palette":{"name":"x","colors":["#112233"]}}""")]
    [InlineData("""{"auraWave":1,"palette":{"name":"x","colors":[]}}""")]
    [InlineData("""{"auraWave":1,"palette":{"name":"x","colors":["#1","red",5]}}""")]
    [InlineData("""{"auraWave":1,"palette":{"name":"x","colors":["#+12345"]}}""")]
    [InlineData("""{"auraWave":1,"palette":{"name":"\u202e\u0007","colors":["#112233"]}}""")]
    [InlineData("""{"auraWave":1,"palette":{"colors":["#112233"]}}""")]
    [InlineData("""{"auraWave":1,"music":{"name":"x"}}""")]
    [InlineData("""{"auraWave":1,"music":{"name":"x","settings":{"style":9}}}""")]
    [InlineData("""{"auraWave":1,"preset":{"name":"x","layers":[{"effect":"solid","colors":[]}]}}""")]
    [InlineData("""{"auraWave":1,"preset":{"name":"x","layers":[{"effect":"solid"}]},"palette":{"name":"x","colors":["#112233"]}}""")]
    [InlineData("""{"auraWave":1,"preset":{"name":"x","layers":[{"effect":"solid","lamps":[[[[[[[[[1]]]]]]]]]}]}}""")]
    public void Bad_files_are_refused_and_nothing_is_saved(string json)
    {
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, "bad.txt");
        File.WriteAllText(path, json);
        var library = new UserLibrary(_folder);
        Assert.Throws<FormatException>(() => library.Import(path));
        Assert.Empty(library.Items);
        Assert.Empty(Directory.GetFiles(_folder, "*.aurawave"));
    }

    [Fact]
    public void Huge_files_and_too_many_layers_are_refused()
    {
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, "big.txt");
        File.WriteAllText(path, new string(' ', UserFile.MaxBytes) + Rich().ToJson());
        Assert.Throws<FormatException>(() => new UserLibrary(_folder).Import(path));
        var many = Preset(Enumerable.Repeat(new Layer(EffectKind.Solid), Profile.MaxLayers + 1).ToArray());
        Assert.Throws<FormatException>(() => UserFile.FromJson(many.ToJson()));
    }

    [Fact]
    public void A_damaged_file_in_the_folder_is_skipped_and_kept()
    {
        new UserLibrary(_folder).Save(Rich());
        string bad = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".aurawave");
        File.WriteAllText(bad, "{ broken");
        var library = new UserLibrary(_folder);
        Assert.Single(library.Items);
        Assert.Equal(1, library.Skipped);
        Assert.True(File.Exists(bad));
    }

    [Fact]
    public void Wild_values_are_pulled_into_range()
    {
        var p = UserFile.FromJson("""
            {"auraWave":1,"preset":{"name":"  A\u0000\u202eB\n ","speed":1e30,"brightness":-1,"layers":[
              {"effect":"wave","speed":-1e30,"scale":1e30,"brightness":99,"softness":-4,"lamps":[3,3,-7,2000000000,1]}]}}
            """).Preset!;
        Assert.Equal("AB", p.Name);
        Assert.Equal((Profile.MaxSpeed, Profile.MinBrightness), (p.Speed, p.Brightness));
        var l = p.Layers[0];
        Assert.Equal((-2f, 8f, 1f, 0f), (l.Speed, l.Scale, l.Brightness, l.Softness));
        Assert.Equal([1, 3], l.Lamps!);
        Assert.Equal(UserFile.MaxName, UserFile.CleanText(new string('x', 500), UserFile.MaxName).Length);
    }

    [Fact]
    public void Whatever_users_make_or_import_stays_under_the_flash_limit()
    {
        var random = new Random(7);
        float Any(float lo, float hi) => lo + (hi - lo) * random.NextSingle();
        T Pick<T>() where T : struct, Enum => Enum.GetValues<T>()[random.Next(Enum.GetValues<T>().Length)];
        var profiles = Enumerable.Range(0, 60).Select(n => new Profile("Fuzz " + n, Enumerable.Range(0, random.Next(1, 6)).Select(_ => new Layer(Pick<EffectKind>())
        {
            Blend = Pick<BlendMode>(), Speed = random.Next(2) == 0 ? 2 : Any(-2, 2), Scale = Any(0, 8), Angle = Any(-360, 360), Depth = 1,
            Opacity = Any(0.5f, 1), Softness = random.Next(2) * Any(0, 1), Brightness = Any(0.5f, 1),
            Colors = random.Next(3) == 0 ? null : Enumerable.Range(0, random.Next(1, 9)).Select(_ => random.Next(2) == 0 ? RgbColor.Black : new RgbColor((byte)random.Next(256), (byte)random.Next(256), 255)).ToArray(),
            Lamps = random.Next(2) == 0 ? null : Enumerable.Range(0, 16).Where(_ => random.Next(2) == 0).ToArray(),
        }).ToArray()) { Speed = 2, Softness = 0 }).ToList();

        Parallel.ForEach(profiles, profile =>
        {
            var time = new FakeTimeProvider();
            var device = new SimulatedLampDevice(time: time);
            using var player = new EffectPlayer(device, UserFile.FromJson(new UserFile { Preset = profile }.ToJson()).Preset!, time);
            for (int ms = 0; ms < 15_000; ms += 11) { player.Tick(); time.Advance(TimeSpan.FromMilliseconds(11)); }
            FlashCheck.AssertNoFlashing(device);
        });
    }

    [Fact]
    public void Editing_wildly_while_it_plays_is_safe()
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        using var player = new EffectPlayer(device, Presets.All[0], time);
        for (int ms = 0; ms < 30_000; ms += 11)
        {
            bool odd = ms / 55 % 2 == 1; // a new color, light group and layer order 18 times a second
            player.Play(new Profile("x", [new(EffectKind.Solid) { Colors = [odd ? RgbColor.White : RgbColor.Black] }, new(EffectKind.Solid) { Colors = [odd ? Red : Blue], Lamps = odd ? [0, 5] : [1, 2, 3] }]), crossfade: false);
            player.Tick();
            time.Advance(TimeSpan.FromMilliseconds(11));
        }
        FlashCheck.AssertNoFlashing(device);
    }

    [Fact]
    public void A_layer_lights_only_its_own_lights_until_softened()
    {
        var one = new Layer(EffectKind.Solid) { Colors = [Red], Lamps = [2] };
        var colors = Render(0, one);
        Assert.Equal(Red, colors[2]);
        Assert.All(colors.Where((_, i) => i != 2), c => Assert.Equal(RgbColor.Black, c));
        Assert.True(Render(0, one with { Softness = 1 })[1].R > 20);
        Assert.InRange(Render(0, one with { Brightness = 0.5f })[2].R, 115, 140);
    }

    [Fact]
    public void Layers_stack_in_order_and_hidden_ones_are_left_out()
    {
        Layer red = new(EffectKind.Solid) { Colors = [Red] }, blue = new(EffectKind.Solid) { Colors = [Blue] };
        Assert.Equal(Blue, Render(0, red, blue)[0]);
        Assert.Equal(Red, Render(0, blue, red)[0]);
        Assert.Equal(Red, Render(0, red, blue with { Hidden = true })[0]);
        Assert.Equal(new RgbColor(255, 0, 255), Render(0, red, blue with { Blend = BlendMode.Add })[0]);
    }

    [Fact]
    public void A_gradient_runs_from_the_first_color_to_the_last_in_its_direction()
    {
        var gradient = new Layer(EffectKind.Solid) { Colors = [Red, Blue] };
        var across = Render(0, gradient);
        Assert.True(across[7].R > 240 && across[7].B < 30 && across[6].B > 240 && across[6].R < 30); // the two back corners
        var down = Render(0, gradient with { Angle = 90 });
        Assert.True(down[7].R > 240 && down[13].B > 240);
    }

    [Fact]
    public void Ripple_and_color_cycle_move()
    {
        foreach (var effect in new[] { EffectKind.Ripple, EffectKind.Cycle })
        {
            var layer = new Layer(effect) { Colors = [Red, Blue], Speed = 1, Depth = 1 };
            Assert.NotEqual(Render(0, layer)[0], Render(0.4, layer)[0]);
        }
    }

    [Fact]
    public void Undo_and_redo_walk_through_steps_and_a_drag_is_one_step()
    {
        var time = new FakeTimeProvider();
        var h = new EditHistory<int>(0, time);
        h.Change(1);
        for (int i = 2; i <= 10; i++) { h.Change(i, "speed"); time.Advance(TimeSpan.FromMilliseconds(50)); }
        Assert.True(h.Undo()); Assert.Equal(1, h.Current);
        Assert.True(h.Undo()); Assert.Equal(0, h.Current);
        Assert.False(h.Undo());
        Assert.True(h.Redo()); Assert.True(h.Redo()); Assert.Equal(10, h.Current);
        h.Undo(); h.Change(5);
        Assert.False(h.CanRedo);
    }
}

public class SimpleLookTests
{
    [Fact]
    public void Surprise_looks_are_valid_lit_and_calm()
    {
        var random = new Random(4);
        for (int n = 0; n < 60; n++)
        {
            var look = Surprise.Make(random) with { Name = "Surprise" };
            Assert.Equal(look.ToJson(), Profile.FromJson(look.ToJson()).ToJson());
            var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
            var device = new SimulatedLampDevice(time: time);
            using var player = new EffectPlayer(device, look with { Speed = Profile.MaxSpeed }, time);
            for (int ms = 0; ms < 12_000; ms += 20) { player.Tick(); time.Advance(TimeSpan.FromMilliseconds(20)); }
            FlashCheck.AssertNoFlashing(device);
            Assert.All(Enumerable.Range(0, 16), i => Assert.True(device.Frames.Max(f => Math.Max(f.Colors[i].R, Math.Max(f.Colors[i].G, f.Colors[i].B))) > 40));
        }
    }

    [Fact]
    public void A_cover_gives_its_own_strong_colors()
    {
        static byte[] Picture(params (byte R, byte G, byte B)[] parts) => Enumerable.Range(0, 900).SelectMany(i => { var c = parts[i * parts.Length / 900]; return new byte[] { c.B, c.G, c.R, 255 }; }).ToArray();
        var colors = CoverColors.Pick(Picture((200, 30, 40), (20, 60, 180), (30, 30, 30), (240, 240, 240)))!.Colors;
        Assert.Contains(colors, c => c.R > 200 && c.B < 120);
        Assert.Contains(colors, c => c.B > 200 && c.R < 120);
        Assert.InRange(CoverColors.Pick(Picture((90, 70, 20)))!.Colors.Count, 3, 5);
        Assert.Null(CoverColors.Pick(Picture((20, 20, 20), (200, 200, 200))));
        Assert.Null(CoverColors.Pick([]));
    }

    [Fact]
    public void Music_setups_from_1_1_still_open()
    {
        var old = UserFile.FromJson("""{"auraWave":1,"music":{"name":"Mine","settings":{"style":"bassPulse","palette":"Lava","sensitivity":1.4,"smoothness":0.2,"brightness":0.8}}}""").Music!.Settings;
        Assert.Equal((MusicStyle.BassPulse, "Lava", MusicIntensity.Vibe, 1.4f), (old.Style, old.Palette, old.Intensity, old.Sensitivity));
        var made = new UserFile { Music = new("New", new() { Style = MusicStyle.Orbit, Intensity = MusicIntensity.Party }) };
        var back = UserFile.FromJson(made.ToJson()).Music!.Settings;
        Assert.Equal((MusicStyle.Orbit, MusicIntensity.Party, Palette.AutoMix), (back.Style, back.Intensity, back.Palette));
        Assert.Throws<FormatException>(() => UserFile.FromJson("""{"auraWave":1,"music":{"name":"x","settings":{"intensity":"extreme"}}}"""));
    }
}
