using System.Diagnostics;
using System.IO.Pipes;
using AuraWave.Core;

namespace AuraWave.Core.Tests;

/// <summary>Tests in real time run one after the other and not beside the busy ones, so load can't bend their timing.</summary>
[CollectionDefinition("Real time", DisableParallelization = true)]
public class RealTime;

[Collection("Real time")]
public class KeyboardDriverTests
{
    private static byte[] Raw(byte command, byte length = 0, ushort offset = 0)
    {
        var p = new byte[64];
        (p[0], p[3], p[4], p[5], p[6]) = (4, command, length, (byte)offset, (byte)(offset >> 8));
        int sum = p.Skip(3).Sum(b => b);
        (p[1], p[2]) = ((byte)sum, (byte)(sum >> 8));
        return p;
    }

    private static bool WaitFor(Func<bool> done, int ms = 4000)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) { if (done()) return true; Thread.Sleep(2); }
        return done();
    }

    private static (KreoKeyboard Keyboard, LightingSession Lights) Start(KeyboardPort port)
    {
        var keyboard = new KreoKeyboard(port);
        return (keyboard, new LightingSession(keyboard));
    }

    private static bool Play(LightingSession lights, Func<bool> until, int ms = 4000) => WaitFor(() => { lights.Tick(); Thread.Sleep(4); return until(); }, ms);

    [Fact]
    public void Every_command_except_the_two_is_refused_and_never_written()
    {
        var port = new FakeKreoPort();
        for (int command = 0; command < 256; command++)
            foreach (byte length in new byte[] { 0, 1, 3, 56 })
            {
                bool good = command == 0x12 && length > 0 || command == 0x13 && length == 0;
                int before = port.Sent.Count;
                if (good) port.Send(Raw((byte)command, length));
                else Assert.Throws<InvalidOperationException>(() => port.Send(Raw((byte)command, length)));
                Assert.Equal(before + (good ? 1 : 0), port.Sent.Count);
            }
        Assert.All(port.Sent, s => Assert.True(s.Packet[3] is 0x12 or 0x13));
    }

    [Fact]
    public void Damaged_packets_are_refused()
    {
        var good = KreoPacket.Live(56, [1, 2, 3]);
        Assert.True(KreoPacket.IsAllowed(good));
        for (int i = 0; i < 64; i++)
        {
            var bad = (byte[])good.Clone();
            bad[i] ^= 0x41;
            Assert.False(KreoPacket.IsAllowed(bad), $"byte {i}");
        }
        Assert.False(KreoPacket.IsAllowed(good.AsSpan(0, 63)));
        Assert.False(KreoPacket.IsAllowed(new byte[65]));
        Assert.False(KreoPacket.IsAllowed(Raw(0x12, 3, 382))); // past the end of the color table
        Assert.False(KreoPacket.IsAllowed(Raw(0x12, 57)));
        Assert.False(KreoPacket.IsAllowed(Raw(0x13, 0, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => KreoPacket.Live(383, [1, 2]));
    }

    [Fact]
    public void Packets_have_the_expected_bytes()
    {
        var live = KreoPacket.Live(0x0138, [0x10, 0x20, 0xF0]);
        // 12 + 03 + 38 + 01 + 10 + 20 + F0 = 016E
        Assert.Equal([0x04, 0x6E, 0x01, 0x12, 0x03, 0x38, 0x01, 0x00, 0x10, 0x20, 0xF0], live[..11]);
        Assert.All(live[11..], b => Assert.Equal(0, b));
        Assert.Equal([0x04, 0x13, 0x00, 0x13], KreoPacket.End()[..4]);
        Assert.All(KreoPacket.End()[4..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void Colors_arrive_at_the_right_light_and_the_lights_are_handed_back()
    {
        var port = new FakeKreoPort();
        var (keyboard, lights) = Start(port);
        lights.SetTarget(0, new(10, 20, 30));
        lights.SetTarget(18, new(40, 50, 60)); // its three bytes are split over two packets
        lights.SetTarget(127, new(70, 80, 90));
        Assert.True(Play(lights, () => port.Slot(127) == new RgbColor(70, 80, 90)));
        Assert.Equal((new RgbColor(10, 20, 30), new RgbColor(40, 50, 60), RgbColor.Black), (port.Slot(0), port.Slot(18), port.Slot(1)));
        keyboard.Dispose();
        Assert.Equal(0x13, port.Sent[^1].Packet[3]);
        Assert.True(keyboard.HandedBack && port.Closed && !port.ShowsLiveColors);
        Assert.Equal(KeyboardFault.None, keyboard.Fault);
        int sent = port.Sent.Count;
        keyboard.Dispose();
        Thread.Sleep(250);
        Assert.Equal(sent, port.Sent.Count);
    }

    [Fact]
    public void Nothing_is_sent_before_there_is_a_color_and_no_end_either()
    {
        var port = new FakeKreoPort();
        new KreoKeyboard(port).Dispose();
        Assert.Empty(port.Sent);
        Assert.True(port.Closed);
    }

    [Fact]
    public void Updates_keep_their_distance_and_steady_colors_are_kept_alive()
    {
        var port = new FakeKreoPort();
        var (keyboard, lights) = Start(port);
        int n = 0;
        Play(lights, () => { lights.SetAll(new(0, (byte)(40 + n++ % 20), 60)); return false; }, 2500);
        lights.SetAll(new(0, 50, 60));
        Play(lights, () => false, 1200);
        keyboard.Dispose();
        var starts = port.Sent.Where(s => s.Packet[3] == 0x12 && (s.Packet[5] | s.Packet[6] << 8) == 56).Select(s => s.At).ToList(); // the second packet of each full update
        Assert.True(starts.Count > 8);
        Assert.All(starts.Zip(starts.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds), ms => Assert.True(ms > 150, $"{ms} ms"));
        var all = port.Sent.Select(s => s.At).ToList();
        Assert.All(all.Zip(all.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds), ms => Assert.True(ms < 400, $"{ms} ms"));
        keyboard.Interval = TimeSpan.Zero;
        Assert.Equal(KreoKeyboard.FastestInterval, keyboard.Interval);
    }

    public static TheoryData<string, KeyboardFault> Problems => new()
    {
        { "silent", KeyboardFault.NoAnswer }, { "refuses", KeyboardFault.Refused }, { "other", KeyboardFault.NoAnswer }, { "unplugged", KeyboardFault.Unplugged },
    };

    [Theory, MemberData(nameof(Problems))]
    public void The_first_problem_stops_it(string kind, KeyboardFault fault)
    {
        var port = new FakeKreoPort();
        var (keyboard, lights) = Start(port);
        lights.SetAll(KeyboardTest.Dim);
        Assert.True(Play(lights, () => port.Sent.Count > 20));
        int liveBefore = 0;
        if (kind == "unplugged") port.Unplugged = true;
        else port.Answer = r =>
        {
            if (r[3] == 0x13) return r;
            liveBefore++;
            if (kind == "silent") return null;
            if (kind == "refuses") r[7] = 2; else r[3] = 0x55;
            return r;
        };
        Assert.True(WaitFor(() => port.Closed));
        Assert.Equal(fault, keyboard.Fault);
        Assert.False(keyboard.IsAvailable);
        Assert.InRange(liveBefore, 0, 1);
        if (kind != "unplugged") { Assert.Equal(0x13, port.Sent[^1].Packet[3]); Assert.True(keyboard.HandedBack); }
        Assert.Equal(kind is "refuses" or "other", keyboard.OddAnswer is not null);
    }

    [Fact]
    public void A_stalled_app_gives_the_lights_back()
    {
        var port = new FakeKreoPort();
        var (keyboard, lights) = Start(port);
        lights.SetAll(KeyboardTest.Dim);
        Assert.True(Play(lights, () => port.ShowsLiveColors));
        Assert.True(WaitFor(() => port.Closed, 5000)); // no more ticks
        Assert.Equal((KeyboardFault.AppStalled, true), (keyboard.Fault, keyboard.HandedBack));
    }

    [Fact]
    public void The_port_works_over_a_real_Windows_stream()
    {
        string name = "aurawave-test-" + Guid.NewGuid();
        using var far = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096);
        var near = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        near.Connect(2000);
        far.WaitForConnection();
        using var port = new StreamPort(near);
        Assert.Null(port.Receive(TimeSpan.FromMilliseconds(30))); // gives up in time, and still works afterwards
        port.Send(KreoPacket.End());
        var heard = new byte[64];
        far.ReadExactly(heard);
        Assert.Equal(KreoPacket.End(), heard);
        far.Write(heard);
        Assert.Equal(heard, port.Receive(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => port.Send(Raw(0x06, 1)));
        far.Dispose();
        Assert.Throws<IOException>(() => port.Receive(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Only_the_guarded_port_can_write()
    {
        // No port offers its own way to write.
        foreach (var type in typeof(KeyboardPort).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(KeyboardPort))))
            Assert.DoesNotContain(type.GetMethods(), m => m.DeclaringType == type && m.Name is "Write" or "Send" && m.DeclaringType != typeof(KeyboardPort));
    }
}

[Collection("Real time")]
public class KeyboardTestTests
{
    private static void Until(KeyboardTest test, Func<bool> done, int ms = 6000)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.ElapsedMilliseconds < ms, $"took too long in {test.Stage}");
            test.Tick();
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void The_first_step_lights_one_dim_key_and_a_no_ends_it()
    {
        var port = new FakeKreoPort();
        using var test = new KeyboardTest(port);
        Until(test, () => port.Slot(KeyboardTest.EscSlot) == KeyboardTest.Dim);
        Assert.All(Enumerable.Range(1, 127), s => Assert.Equal(RgbColor.Black, port.Slot(s)));
        test.AnswerFirstKey(false, "Nothing happened");
        Assert.Equal(TestStage.Stopped, test.Stage);
        Assert.True(port.Closed && test.Result.LightsHandedBack);
        Assert.Contains("Nothing happened", test.Result.ToJson());
    }

    [Fact]
    public void The_walk_builds_the_map_and_can_go_back()
    {
        var port = new FakeKreoPort();
        using var test = new KeyboardTest(port);
        Until(test, () => port.Slot(0) == KeyboardTest.Dim);
        test.AnswerFirstKey(true, "It lit");
        Assert.False(test.Press("Esc")); // too early: the light may still be changing
        Thread.Sleep(720);
        Assert.True(test.Press("Esc"));
        Until(test, () => port.Slot(8) == KeyboardTest.Dim && port.Slot(0) == RgbColor.Black);
        Thread.Sleep(720);
        Assert.False(test.Press("Esc")); // once more is needed for a key that is already matched
        Assert.True(test.Press("Esc"));
        test.Back();
        Thread.Sleep(720);
        Assert.True(test.Press("F1"));
        Thread.Sleep(720);
        test.NothingLit();
        Assert.Equal(new Dictionary<int, string> { [0] = "Esc", [8] = "F1" }, test.Result.Keys);
        Assert.Equal([16], test.Result.NotLit);
        test.Stop();
        Assert.False(port.ShowsLiveColors);
    }

    [Theory, InlineData(1, true), InlineData(12, false)]
    public void The_speed_check_climbs_and_stops_when_the_keyboard_cannot_keep_up(int answerMs, bool fast)
    {
        var port = new FakeKreoPort { Delay = TimeSpan.FromMilliseconds(answerMs) };
        using var test = new KeyboardTest(port);
        Until(test, () => port.ShowsLiveColors);
        test.AnswerFirstKey(true, "It lit");
        test.SkipToSpeedCheck();
        Until(test, () => !test.Running, 60_000);
        Assert.Equal(TestStage.Finished, test.Stage);
        Assert.True(port.Closed && !port.ShowsLiveColors);
        Assert.False(test.Result.Speeds[^1].Clean && !fast);
        Assert.InRange(test.BestSpeed, 5, fast ? 30 : 12);
        Assert.All(port.Sent, s => Assert.True(s.Packet[3] is 0x12 or 0x13));
    }

    [Fact]
    public void The_walk_tries_every_light_once_and_then_the_rest_together()
    {
        Assert.Equal(82, KeyboardTest.ExpectedSlots.Values.Distinct().Count());
        Assert.All(KeyboardTest.ExpectedSlots.Values, s => Assert.InRange(s, 0, 127));
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var test = new KeyboardTest(new FakeKreoPort(), time);
        test.AnswerFirstKey(true, "It lit");
        for (int i = 0; i < 82; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(test.Press(test.ExpectedKey!));
        }
        Assert.Equal(TestStage.OtherLights, test.Stage);
        Assert.Equal(KeyboardTest.ExpectedSlots.ToDictionary(e => e.Value, e => e.Key), test.Result.Keys);
        time.Advance(TimeSpan.FromSeconds(1));
        test.AnswerOtherLights(true);
        Assert.Equal((TestStage.KeyWalk, 46), (test.Stage, test.Progress.All));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(test.Press("Home"));
    }

    [Fact]
    public void The_short_check_lights_two_keys_and_settles_which_is_which()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var port = new FakeKreoPort();
        using var test = new KeyboardTest(port, time, ["Insert", "End"]);
        void Wait(int slot) => Assert.True(SpinWait.SpinUntil(() => { test.Tick(); time.Advance(TimeSpan.FromMilliseconds(15)); Thread.Sleep(1); return port.Slot(slot) == KeyboardTest.Dim; }, 5000));
        Wait(115);
        Assert.Equal(1, Enumerable.Range(0, 128).Count(s => port.Slot(s) != RgbColor.Black));
        time.Advance(TimeSpan.FromSeconds(1)); // long enough lit
        Assert.True(test.Press("End")); // the other way round than expected
        Wait(114);
        time.Advance(TimeSpan.FromSeconds(1)); // long enough lit
        Assert.True(test.Press("Insert"));
        Assert.Equal(TestStage.Finished, test.Stage);
        Assert.True(test.Result.LightsHandedBack && port.Closed);

        var whole = KeyboardLightsTests.Found().With(test.Result.Keys, DateTime.Now);
        var map = KeyboardMap.From(whole)!;
        Assert.Empty(map.Missing);
        Assert.Equal(("End", "Insert"), (KeyboardLayout.Compact75.Keys[map.KeyOfSlot[115]].Name, KeyboardLayout.Compact75.Keys[map.KeyOfSlot[114]].Name));
    }

    [Fact]
    public void Unplugging_ends_the_test()
    {
        var port = new FakeKreoPort();
        using var test = new KeyboardTest(port);
        Until(test, () => port.ShowsLiveColors);
        port.Unplugged = true;
        Until(test, () => !test.Running);
        Assert.Equal((TestStage.Stopped, KeyboardFault.Unplugged), (test.Stage, test.Problem));
    }

    [Fact]
    public void Every_key_of_the_layout_can_be_recognized()
    {
        var names = Enumerable.Range(1, 95).SelectMany(c => new[] { KeyNames.FromScanCode((uint)c, false), KeyNames.FromScanCode((uint)c, true) }).ToHashSet();
        Assert.Equal(["Fn"], KeyboardLayout.Compact75.Keys.Select(k => k.Name).Where(n => !names.Contains(n)));
    }
}
