using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class PlugTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Quick_replugging_changes_nothing_until_it_stays()
    {
        var time = new FakeTimeProvider();
        var plug = new Settled(false, Ms(400), Ms(700), time);
        int changes = 0;
        void Run(bool seen, int ms) { for (int i = 0; i < ms; i += 10) { if (plug.Update(seen)) changes++; time.Advance(Ms(10)); } }
        for (int i = 0; i < 20; i++) { Run(true, 200); Run(false, 100); }
        Assert.Equal((0, false), (changes, plug.Value));
        Run(true, 500);
        Assert.Equal((1, true), (changes, plug.Value));
        for (int i = 0; i < 20; i++) { Run(false, 300); Run(true, 50); }
        Assert.Equal((1, true), (changes, plug.Value));
        Run(false, 800);
        Assert.Equal((2, false), (changes, plug.Value));
    }

    [Theory, InlineData(SyncMode.OneSurface), InlineData(SyncMode.Matching), InlineData(SyncMode.Separate)]
    public void Without_the_keyboard_the_laptop_plays_on_exactly_as_if_it_were_alone(SyncMode sync)
    {
        var time = new FakeTimeProvider();
        var layout = KeyboardLayout.Compact75;
        using SimulatedLampDevice laptop = new(time: time), alone = new(time: time), keyboard = SimulatedLampDevice.Keyboard(layout, Ms(50), time);
        var look = Presets.All.First(p => p.Name == "Rainbow Flow");
        using var player = new SyncedPlayer([laptop, keyboard], look, () => SoundFrame.Silence, time);
        using var normal = new SyncedPlayer([alone], look, () => SoundFrame.Silence, time);
        var (a, b) = new Desk { Sync = sync }.Surfaces(layout, laptop.Lamps);
        void Run(int ms) { for (int i = 0; i < ms; i += 11) { player.Tick(); normal.Tick(); time.Advance(Ms(11)); } }

        for (int round = 0; round < 5; round++) // in and out again and again
        {
            player.SetPresent(1, true);
            player.Arrange([a, b], sync == SyncMode.Separate);
            Run(700);
            player.SetPresent(1, false);
            player.Arrange([null, null], sync == SyncMode.Separate);
            Run(700);
        }
        Run(3000);
        Assert.Equal(alone.Current, laptop.Current);
        var before = keyboard.Current.ToArray();
        Run(500);
        Assert.Equal(before, keyboard.Current);
    }

    [Fact]
    public void Repeated_replugging_never_flashes()
    {
        var time = new FakeTimeProvider();
        var layout = KeyboardLayout.Compact75;
        using SimulatedLampDevice laptop = new(time: time), keyboard = SimulatedLampDevice.Keyboard(layout, Ms(33), time);
        using var player = new SyncedPlayer([laptop, keyboard], Presets.All.First(p => p.Name == "Rainbow Flow"), () => SoundFrame.Silence, time);
        var surfaces = new Desk().Surfaces(layout, laptop.Lamps);
        for (int i = 0; i < 1500; i++)
        {
            if (i % 40 == 0) // faster than the app ever does it
            {
                bool there = i / 40 % 2 == 0;
                player.SetPresent(1, there);
                player.Arrange(there ? [surfaces.Laptop, surfaces.Keyboard] : [null, null], false);
            }
            player.Tick();
            time.Advance(Ms(11));
        }
        FlashCheck.AssertNoFlashing(laptop.Frames);
        FlashCheck.AssertNoFlashing(keyboard.Frames);
    }

    [Fact]
    public void An_absent_keyboard_keeps_its_look_and_asks_for_no_sound()
    {
        var time = new FakeTimeProvider();
        using SimulatedLampDevice laptop = new(time: time), keyboard = SimulatedLampDevice.Keyboard(KeyboardLayout.Compact75, Ms(50), time);
        using var player = new SyncedPlayer([laptop, keyboard], Presets.All[0], () => SoundFrame.Silence, time);
        player.Arrange([null, null], separate: true);
        player.Choose(1);
        player.PlayMusic();
        Assert.True(player.AnyMusic);
        player.Choose(0);
        player.SetPresent(1, false);
        Assert.False(player.AnyMusic);
        player.SetPresent(1, true);
        Assert.True(player.AnyMusic);
    }

    [Fact]
    public void Key_colors_survive_being_changed_and_saved_without_the_keyboard()
    {
        var look = Presets.All[0] with { KeyColors = new Dictionary<string, RgbColor> { ["W"] = new(255, 0, 0), ["Esc"] = new(0, 0, 255) } };
        using var laptop = new SimulatedLampDevice();
        using var player = new SyncedPlayer([laptop], look, () => SoundFrame.Silence);
        player.Play(player.Profile with { Speed = 1.5f, Palette = "Ocean" }, crossfade: true);
        Assert.Equal(look.KeyColors, player.Profile.KeyColors);
    }
}
