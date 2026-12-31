using System.Diagnostics;
using AuraWave.Core;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

[Collection("Real time")]
public class KeyboardLightsTests
{
    private static readonly KeyboardLayout Layout = KeyboardLayout.Compact75;

    /// <summary>What the guided test found on the real keyboard: every key but Insert and End, which weren't in the picture then.</summary>
    internal static KeyboardTestResult Found() => new()
    {
        Passed = true, Keys = KeyboardTest.ExpectedSlots.Where(e => e.Key is not ("Insert" or "End")).ToDictionary(e => e.Value, e => e.Key),
    };

    private static KeyboardMap Map => KeyboardMap.From(Found())!;

    /// <summary>Runs the switch in fast time against a pretend keyboard, which itself works in real time.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly FakeTimeProvider Time = new();
        public readonly List<FakeKreoPort> Ports = [];
        public readonly RgbColor[] Keys = Enumerable.Repeat(new RgbColor(200, 100, 50), 82).ToArray();
        public readonly KeyboardLights Lights;
        public bool Plugged = true;
        public Func<FakeKreoPort?> Make = () => new FakeKreoPort { Delay = TimeSpan.Zero };

        public Rig() => Lights = new(() => { var port = Make(); if (port is not null) lock (Ports) Ports.Add(port); return port; }, Time);
        public FakeKreoPort Port => Ports[^1];

        public bool Until(Func<bool> done, int ms = 5000)
        {
            int round = 0;
            for (var watch = Stopwatch.StartNew(); watch.ElapsedMilliseconds < ms;)
            {
                Lights.Tick(Keys, Plugged, 1, TimeSpan.FromMilliseconds(42));
                if (done()) return true;
                Time.Advance(TimeSpan.FromMilliseconds(16));
                if (++round % 5 == 0) Thread.Sleep(1); // several times faster than real time
            }
            return false;
        }

        public bool TurnOn()
        {
            Lights.TurnOn(Map);
            return Until(() => Lights.State == KeyboardLightState.On && Port.Slot(0) == Keys[0]);
        }

        public void Dispose() => Lights.Dispose();
    }

    [Fact]
    public void The_found_map_lights_every_key_and_nothing_else()
    {
        Assert.Empty(Map.Missing);
        Assert.Equal(82, Map.KeyOfSlot.Count(k => k >= 0));
        using var rig = new Rig();
        for (int i = 0; i < 82; i++) rig.Keys[i] = new((byte)(100 + i), (byte)(255 - i), 90);
        Assert.True(rig.TurnOn());
        Assert.True(rig.Until(() => rig.Port.Slot(123) == rig.Keys[Layout.Keys.ToList().FindIndex(k => k.Name == "Page Up")]));
        for (int slot = 0; slot < KreoPacket.Slots; slot++)
            Assert.Equal(Map.KeyOfSlot[slot] is >= 0 and var key ? rig.Keys[key] : RgbColor.Black, rig.Port.Slot(slot));
        Assert.Equal(RgbColor.Black, rig.Port.Slot(6));
        Assert.All(rig.Port.Sent, s => Assert.True(KreoPacket.IsAllowed(s.Packet)));
    }

    [Fact]
    public void Only_a_test_that_went_well_gives_a_map_and_it_survives_saving()
    {
        Assert.Null(KeyboardMap.From(null));
        Assert.Null(KeyboardMap.From(Found() with { Passed = false }));
        var read = KeyboardMap.From(KeyboardTestResult.FromJson(Found().ToJson()));
        Assert.Equal(Map.KeyOfSlot, read!.KeyOfSlot);
        Assert.Null(KeyboardTestResult.FromJson("not a result"));
    }

    [Fact]
    public void A_short_walk_is_filled_up_without_using_a_light_twice()
    {
        var map = KeyboardMap.From(new() { Passed = true, Keys = new Dictionary<int, string> { [8] = "F2" }, NotLit = [24] })!;
        Assert.Equal("F2", Layout.Keys[map.KeyOfSlot[8]].Name);
        Assert.Equal(-1, map.KeyOfSlot[24]);
        Assert.Equal(1, map.KeyOfSlot.Count(k => k >= 0 && Layout.Keys[k].Name == "F2"));
        Assert.Contains("F1", map.Missing);
    }

    [Fact]
    public void Switching_off_hands_the_lights_back()
    {
        using var rig = new Rig();
        Assert.True(rig.TurnOn());
        rig.Lights.TurnOff();
        Assert.Equal(KreoPacket.EndLiveColors, rig.Port.Sent[^1].Packet[3]);
        Assert.True(rig.Port.Closed && rig.Lights.HandedBack);
        Assert.Equal((KeyboardLightState.Off, KeyboardFault.None), (rig.Lights.State, rig.Lights.Problem));
        int sent = rig.Port.Sent.Count;
        rig.Until(() => false, 200);
        Assert.Equal(sent, rig.Port.Sent.Count);
    }

    [Fact]
    public void Sleep_hands_back_at_once_and_waking_carries_on()
    {
        using var rig = new Rig();
        Assert.True(rig.TurnOn());
        var first = rig.Port;
        rig.Lights.Sleep();
        Assert.Equal(KreoPacket.EndLiveColors, first.Sent[^1].Packet[3]);
        var asleep = rig.Time.GetUtcNow();
        rig.Until(() => rig.Time.GetUtcNow() - asleep > TimeSpan.FromSeconds(10));
        Assert.Single(rig.Ports); // not before it woke up
        rig.Lights.Wake();
        Assert.True(rig.Until(() => rig.Ports.Count == 2 && rig.Lights.State == KeyboardLightState.On));
    }

    [Fact]
    public void After_a_replug_it_carries_on_only_while_the_switch_is_on()
    {
        using var rig = new Rig();
        Assert.True(rig.TurnOn());
        rig.Port.Unplugged = true;
        rig.Plugged = false;
        Assert.True(rig.Until(() => rig.Lights.State == KeyboardLightState.Paused));
        rig.Until(() => false, 300);
        Assert.Single(rig.Ports);
        rig.Plugged = true;
        var back = rig.Time.GetUtcNow();
        Assert.True(rig.Until(() => rig.Ports.Count == 2));
        Assert.True(rig.Time.GetUtcNow() - back >= KeyboardLights.ResumeAfter);
        Assert.True(rig.Until(() => rig.Lights.State == KeyboardLightState.On));

        rig.Port.Unplugged = true;
        rig.Plugged = false;
        Assert.True(rig.Until(() => rig.Lights.State == KeyboardLightState.Paused));
        rig.Lights.TurnOff();
        rig.Plugged = true;
        rig.Until(() => false, 300);
        Assert.Equal(2, rig.Ports.Count);
    }

    [Fact]
    public void A_keyboard_that_objects_turns_the_switch_off()
    {
        using var rig = new Rig();
        Assert.True(rig.TurnOn());
        rig.Port.Answer = p => { p[7] = 1; return p; };
        Assert.True(rig.Until(() => rig.Lights.State == KeyboardLightState.Off));
        Assert.Equal(KeyboardFault.Refused, rig.Lights.Problem);
        rig.Until(() => false, 200);
        Assert.Single(rig.Ports);
    }

    [Fact]
    public void A_loose_cable_or_a_keyboard_that_cannot_be_opened_ends_it()
    {
        using var loose = new Rig();
        Assert.True(loose.TurnOn());
        Assert.True(loose.Until(() => { if (loose.Lights.State == KeyboardLightState.On) loose.Port.Unplugged = true; return loose.Lights.State == KeyboardLightState.Off; }));
        Assert.Equal(4, loose.Ports.Count);

        using var gone = new Rig { Make = () => null };
        gone.Lights.TurnOn(Map);
        Assert.True(gone.Until(() => gone.Lights.State == KeyboardLightState.Off));
        Assert.Equal(KeyboardFault.Unplugged, gone.Lights.Problem);
    }

    [Fact]
    public void Turning_off_while_it_opens_closes_the_keyboard_unused()
    {
        using var open = new ManualResetEventSlim();
        using var rig = new Rig { Make = () => { open.Wait(); return new FakeKreoPort(); } };
        rig.Lights.TurnOn(Map);
        rig.Lights.TurnOff();
        open.Set();
        Assert.True(SpinWait.SpinUntil(() => { lock (rig.Ports) return rig.Ports.Count == 1 && rig.Port.Closed; }, 3000));
        Assert.Empty(rig.Port.Sent);
    }

    [Fact]
    public async Task What_the_real_keyboard_would_receive_never_flashes() => await Task.WhenAll(
        new[] { MusicStyle.KeyBars, MusicStyle.Shockwave, MusicStyle.Fireworks, MusicStyle.BassPulse }
            .Select(style => Task.Factory.StartNew(() => NeverFlashes(style), TaskCreationOptions.LongRunning)));

    private static void NeverFlashes(MusicStyle style)
    {
        // Real time from end to end, with the found map and the fastest rate.
        using var laptop = new SimulatedLampDevice();
        using var preview = SimulatedLampDevice.Keyboard(Layout);
        var port = new FakeKreoPort { Delay = TimeSpan.FromMilliseconds(1) };
        using var lights = new KeyboardLights(() => port);
        var sound = SoundFrame.Silence;
        using var player = new SyncedPlayer([laptop, preview], Presets.All[0], () => sound);
        player.MusicSettings = new() { Style = style, Intensity = MusicIntensity.Party, Sensitivity = 2, Smoothness = 0 };
        player.PlayMusic();
        lights.TurnOn(Map);
        for (var watch = Stopwatch.StartNew(); watch.ElapsedMilliseconds < 8000; Thread.Sleep(10))
        {
            sound = DeskTests.Harsh((int)watch.ElapsedMilliseconds);
            player.Tick();
            lights.Tick(player.Requested(1), true, 1, new Desk { KeyboardRate = Desk.MaxRate }.KeyboardInterval);
        }
        Assert.Equal(KeyboardLightState.On, lights.State);
        var sent = port.Sent;
        lights.TurnOff();

        var frames = new List<(TimeSpan, RgbColor[])>();
        var table = new byte[KreoPacket.TableSize];
        foreach (var (at, packet) in sent)
        {
            packet.AsSpan(8, packet[4]).CopyTo(table.AsSpan(packet[5] | packet[6] << 8));
            frames.Add((TimeProvider.System.GetElapsedTime(sent[0].At, at), Enumerable.Range(0, KreoPacket.Slots).Select(s => new RgbColor(table[s * 3], table[s * 3 + 1], table[s * 3 + 2])).ToArray()));
        }
        Assert.True(frames.Max(f => f.Item2.Max(c => Math.Max(c.R, Math.Max(c.G, c.B)))) > 60);
        FlashCheck.AssertNoFlashing(frames);
    }
}
