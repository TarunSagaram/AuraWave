using System.Numerics;
using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class DeskTests
{
    private static readonly KeyboardLayout Layout = KeyboardLayout.Compact75;
    private static readonly RgbColor Red = new(255, 0, 0), Blue = new(0, 0, 255);

    private sealed class Rig : IDisposable
    {
        public readonly FakeTimeProvider Time = new();
        public readonly SimulatedLampDevice Laptop, Keyboard;
        public readonly SyncedPlayer Player;
        public SoundFrame Sound = SoundFrame.Silence;

        public Rig(Desk desk, Profile? look = null, int rate = 30)
        {
            Laptop = new(time: Time);
            Keyboard = SimulatedLampDevice.Keyboard(Layout, TimeSpan.FromSeconds(1.0 / rate), Time);
            Player = new([Laptop, Keyboard], look ?? Presets.All[0], () => Sound, Time);
            Arrange(desk);
        }

        public void Arrange(Desk desk)
        {
            var (a, b) = desk.Surfaces(Layout, Laptop.Lamps);
            Player.Arrange([a, b], desk.Sync == SyncMode.Separate);
        }

        public void Run(double seconds, Action<int>? each = null)
        {
            for (int ms = 0; ms < seconds * 1000; ms += 11)
            {
                each?.Invoke(ms);
                Player.Tick();
                Time.Advance(TimeSpan.FromMilliseconds(11));
            }
        }

        public void Dispose() => Player.Dispose();
    }

    internal static SoundFrame Harsh(int ms)
    {
        float on = ms / 60 % 2;
        return SoundFrame.Silence with
        {
            IsSilent = false, Drive = 1, Bass = on, LowMid = 1 - on, HighMid = on, Treble = 1 - on, Energy = on, Left = on, Right = 1 - on, Beats = ms / 120, Hits = ms / 60, Drops = ms / 5000, Sections = ms / 3000,
            Spectrum = Enumerable.Range(0, SoundAnalyzer.SpectrumBars).Select(i => (i / 3 + ms / 60) % 2 == 0 ? 1f : 0).ToArray(),
        };
    }

    public static TheoryData<KeyboardPlace> Places => [KeyboardPlace.Front, KeyboardPlace.Left, KeyboardPlace.Right];

    [Theory, MemberData(nameof(Places))]
    public void The_two_never_overlap_and_fill_the_picture(KeyboardPlace place)
    {
        var (size, laptop, keyboard) = new Desk { Place = place }.Arrange(Layout);
        Vector2 l = laptop + Desk.LaptopSize, k = keyboard + Desk.KeyboardSize(Layout);
        Assert.True(l.X <= keyboard.X || k.X <= laptop.X || l.Y <= keyboard.Y || k.Y <= laptop.Y);
        Assert.Equal(size.X, Math.Max(l.X, k.X), 4);
        Assert.Equal(size.Y, Math.Max(l.Y, k.Y), 4);
        Assert.True(Vector2.Min(laptop, keyboard) == Vector2.Zero);
    }

    [Theory, MemberData(nameof(Places))]
    public void A_wave_crosses_from_one_to_the_other_without_a_jump(KeyboardPlace place)
    {
        // Colors depend only on where a light is on the desk, so two lights at the same spot match on both devices.
        var laptop = new SimulatedLampDevice().Lamps;
        var (a, b) = new Desk { Place = place }.Surfaces(Layout, laptop);
        LampInfo At(Vector2 desk, Surface s) => new(0, new(desk - s.Offset, 0), "Control");
        foreach (var kind in Enum.GetValues<EffectKind>())
            for (float t = 0; t <= 1; t += 0.1f)
            {
                var spot = a!.Size * t;
                RgbColor[] one = new RgbColor[1], two = new RgbColor[1];
                var look = new Profile("x", [new(kind) { Colors = [Red, Blue], Angle = 30 }]) { Softness = 0 };
                new EffectEngine([At(spot, a)], a).Render(look, 3.7, one);
                new EffectEngine([At(spot, b!)], b).Render(look, 3.7, two);
                Assert.InRange(Math.Abs(one[0].R - two[0].R) + Math.Abs(one[0].B - two[0].B), 0, 3);
            }
        // And neighbours on both sides of the gap differ no more than the distance between them explains.
        var flow = new Profile("x", [new(EffectKind.Flow) { Colors = [Red, Blue], Scale = 0.5f, Angle = place == KeyboardPlace.Front ? 90 : 0 }]) { Softness = 0 };
        var (l, k) = (new RgbColor[16], new RgbColor[82]);
        new EffectEngine(laptop, a).Render(flow, 1.3, l);
        new EffectEngine(Layout.ToLamps(), b).Render(flow, 1.3, k);
        Vector2 Desk2(LampInfo x, Surface s) => s.Offset + new Vector2(x.Position.X, x.Position.Y);
        var pair = (from x in laptop from y in Layout.ToLamps() orderby Vector2.Distance(Desk2(x, a!), Desk2(y, b!)) select (x, y)).First();
        Assert.InRange(Math.Abs(l[pair.x.Index].R - k[pair.y.Index].R), 0, 70);
    }

    [Fact]
    public void Separate_looks_stay_separate_and_come_back_together()
    {
        var red = new Profile("red", [new(EffectKind.Solid) { Colors = [Red] }]) { Softness = 0 };
        using var rig = new Rig(new Desk { Sync = SyncMode.Separate }, red);
        rig.Player.Choose(1);
        rig.Player.Play(red with { Name = "blue", Layers = [new(EffectKind.Solid) { Colors = [Blue] }] }, true);
        rig.Run(3);
        Assert.Equal((Red, Blue), (rig.Laptop.Current[0], rig.Keyboard.Current[0]));
        rig.Player.PlayMusic();
        Assert.True(rig.Player.PlaysMusic);
        rig.Player.Choose(0);
        Assert.False(rig.Player.PlaysMusic);
        Assert.True(rig.Player.AnyMusic);
        rig.Arrange(new Desk { Sync = SyncMode.Matching });
        rig.Run(3);
        Assert.False(rig.Player.AnyMusic);
        Assert.Equal((Red, Red), (rig.Laptop.Current[0], rig.Keyboard.Current[0]));
    }

    [Fact]
    public void Rearranging_the_desk_over_and_over_never_flashes()
    {
        using var rig = new Rig(new Desk(), Presets.All.First(p => p.Name == "Rainbow Flow") with { Speed = 2 });
        rig.Run(20, ms =>
        {
            if (ms % 110 == 0) rig.Arrange(new Desk { Place = (KeyboardPlace)(ms / 110 % 3), Sync = (SyncMode)(ms / 330 % 3) });
        });
        FlashCheck.AssertNoFlashing(rig.Laptop);
        FlashCheck.AssertNoFlashing(rig.Keyboard);
    }

    [Theory, MemberData(nameof(Places))]
    public void Harsh_music_on_one_surface_never_flashes(KeyboardPlace place) => Parallel.ForEach(
        from style in Enum.GetValues<MusicStyle>() from intensity in Enum.GetValues<MusicIntensity>() select (style, intensity), c =>
    {
        using var rig = new Rig(new Desk { Place = place });
        rig.Player.MusicSettings = new() { Style = c.style, Intensity = c.intensity, Sensitivity = 2, Smoothness = 0 };
        rig.Player.PlayMusic();
        rig.Run(12, ms => rig.Sound = Harsh(ms));
        FlashCheck.AssertNoFlashing(rig.Laptop);
        FlashCheck.AssertNoFlashing(rig.Keyboard);
        Assert.True(rig.Keyboard.Frames.Max(f => f.Colors.Max(x => Math.Max(x.R, Math.Max(x.G, x.B)))) > 60, $"keyboard {c}");
        Assert.True(rig.Laptop.Frames.Max(f => f.Colors.Max(x => Math.Max(x.R, Math.Max(x.G, x.B)))) > 40, $"laptop {c} {rig.Laptop.Frames.Max(f => f.Colors.Max(x => Math.Max(x.R, Math.Max(x.G, x.B))))}");
    });

    [Fact]
    public void Key_bars_rise_from_the_front_row()
    {
        using var rig = new Rig(new Desk());
        rig.Player.MusicSettings = new() { Style = MusicStyle.KeyBars, Smoothness = 0 };
        rig.Player.PlayMusic();
        // Loud bass, no treble, coming and going slowly.
        rig.Run(8, ms => rig.Sound = SoundFrame.Silence with
        {
            IsSilent = false, Drive = 1, Energy = 0.5f,
            Spectrum = Enumerable.Range(0, 48).Select(i => i < 12 ? 0.5f + 0.5f * MathF.Sin(ms / 400f) : 0).ToArray(),
        });
        double Mean(string key) => rig.Keyboard.Frames.Where(f => f.Time.TotalSeconds > 2).Average(f => (double)f.Colors[Layout.Keys.ToList().FindIndex(k => k.Name == key)].Brightness);
        Assert.True(Mean("Left Ctrl") > Mean("A") && Mean("A") > Mean("Esc"), $"{Mean("Left Ctrl")} {Mean("A")} {Mean("Esc")}");
        Assert.True(Mean("Left Ctrl") > 3 * Mean("Right"), $"{Mean("Left Ctrl")} {Mean("Right")}");
    }

    [Theory, InlineData(TypingStyle.Ripple), InlineData(TypingStyle.Sparks), InlineData(TypingStyle.HeatTrail)]
    public void Furious_typing_never_flashes_and_is_forgotten(TypingStyle style)
    {
        using var rig = new Rig(new Desk(), new Profile("x", [new(EffectKind.Solid) { Colors = [new(0, 20, 60)] }]));
        rig.Player.Typing.Style = style;
        string[] keys = ["A", "A", "S", "Space", "A", "P"];
        rig.Run(15, ms => { if (ms % 66 == 0) rig.Player.Press(keys[ms / 66 % keys.Length]); });
        FlashCheck.AssertNoFlashing(rig.Laptop);
        FlashCheck.AssertNoFlashing(rig.Keyboard);
        Assert.Contains(rig.Keyboard.Frames, f => f.Colors.Any(c => c.R > 120));
        Assert.InRange(rig.Player.Typing.Remembered, 1, 16);
        rig.Run(2);
        Assert.Equal(0, rig.Player.Typing.Remembered);
        rig.Player.Press("A");
        rig.Player.Typing.Style = TypingStyle.Off;
        Assert.Equal(0, rig.Player.Typing.Remembered);
        rig.Run(3);
        Assert.InRange(rig.Keyboard.Current.Max(c => c.R), 0, 5);
    }

    [Fact]
    public void Typing_does_nothing_unless_switched_on()
    {
        using var rig = new Rig(new Desk());
        for (int i = 0; i < 50; i++) rig.Player.Press("A");
        Assert.Equal(TypingStyle.Off, rig.Player.Typing.Style);
        Assert.Equal(0, rig.Player.Typing.Remembered);
    }

    [Fact]
    public void Painted_keys_keep_their_color_and_survive_a_file()
    {
        var look = Presets.All[1] with { KeyColors = new Dictionary<string, RgbColor> { ["Esc"] = Red, ["Space"] = Blue } };
        var file = UserFile.FromJson(new UserFile { Preset = look }.ToJson()).Preset!;
        Assert.Equal(look.KeyColors, file.KeyColors);
        using var rig = new Rig(new Desk(), file with { Softness = 1 });
        rig.Run(3);
        Assert.Equal(Red, rig.Keyboard.Current[0]);
        Assert.Equal(Blue, rig.Keyboard.Current[Layout.Keys.ToList().FindIndex(k => k.Name == "Space")]);
        Assert.Null(Profile.FromJson((look with { KeyColors = new Dictionary<string, RgbColor> { ["Nonsense"] = Red } }).ToJson()).KeyColors);
    }

    [Fact]
    public void Rows_columns_and_groups_pick_the_right_keys()
    {
        Key K(string n) => Layout.Keys.First(k => k.Name == n);
        Assert.Equal(15, Layout.RowOf(K("Q")).Count());
        Assert.Contains(K("Q"), Layout.ColumnOf(K("Q")));
        Assert.All(Layout.Keys, k => Assert.InRange(Layout.ColumnOf(k).Count(), 1, 6));
        Assert.All(Layout.Keys, k => Assert.Equal(Layout.ColumnOf(k).Count(), Layout.ColumnOf(k).Select(x => x.Y).Distinct().Count()));
        Assert.Equal([26, 10, 12, 11, 4, 4, 18, 1, 82], Layout.Groups.Select(g => g.Keys.Count));
    }

    [Fact]
    public void The_keyboard_speed_can_change_while_playing()
    {
        using var rig = new Rig(new Desk(), rate: 5);
        rig.Run(2);
        var fast = SimulatedLampDevice.Keyboard(Layout, new Desk { KeyboardRate = 24 }.KeyboardInterval, rig.Time);
        rig.Player.Replace(1, fast);
        int before = rig.Keyboard.Frames.Count;
        rig.Run(4);
        Assert.Equal(before, rig.Keyboard.Frames.Count);
        Assert.InRange(fast.Frames.Count, 60, 100);
        FlashCheck.AssertNoFlashing(fast);
    }

    [Fact]
    public void The_desk_is_saved_and_nonsense_gives_the_normal_one()
    {
        var desk = new Desk { Place = KeyboardPlace.Left, Sync = SyncMode.Matching, KeyboardRate = 12 };
        Assert.Equal(desk, Desk.FromJson(desk.ToJson()));
        Assert.Equal(new Desk(), Desk.FromJson("{nonsense"));
        Assert.Equal(new Desk(), Desk.FromJson("""{"Place":77}"""));
        Assert.Equal(Desk.MaxRate, Desk.FromJson("""{"KeyboardRate":900}""").KeyboardRate);
    }
}
