using System.Reflection;
using AuraWave.Core;
using static AuraWave.Core.Tests.FlashCheck;
using Microsoft.Extensions.Time.Testing;

namespace AuraWave.Core.Tests;

public class SafetyLimiterTests
{
    /// <summary>Runs a pattern on the simulated laptop, calling Tick every few milliseconds.</summary>
    private static SimulatedLampDevice Run(Func<TimeSpan, int, RgbColor> pattern, double seconds = 10,
        int deviceMs = 33, int stepMs = 5, TimeSpan? fade = null)
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(TimeSpan.FromMilliseconds(deviceMs), time);
        using var session = new LightingSession(device, fade, time);
        for (int ms = 0; ms < seconds * 1000; ms += stepMs)
        {
            for (int i = 0; i < device.Lamps.Count; i++)
                session.SetTarget(i, pattern(TimeSpan.FromMilliseconds(ms), i));
            session.Tick();
            time.Advance(TimeSpan.FromMilliseconds(stepMs));
        }
        return device;
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(8), InlineData(15), InlineData(30), InlineData(100)]
    public void Strobe_requests_never_flash_more_than_3_times_a_second(double hz)
    {
        AssertNoFlashing(Run((t, _) => t.TotalSeconds * hz % 1 < 0.5 ? RgbColor.White : RgbColor.Black));
        AssertNoFlashing(Run((t, _) => t.TotalSeconds * hz % 1 < 0.5 ? new(255, 0, 0) : new(0, 0, 255)));
        AssertNoFlashing(Run((t, _) => t.TotalSeconds * hz % 1 < 0.5 ? new(160, 160, 160) : new(110, 110, 110)));
    }

    [Fact]
    public void Random_requests_never_flash_more_than_3_times_a_second()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            int holdMs = random.Next(5, 400);
            var held = new Dictionary<(int, int), RgbColor>();
            AssertNoFlashing(Run((t, lamp) =>
            {
                var key = ((int)t.TotalMilliseconds / holdMs, lamp);
                if (!held.TryGetValue(key, out var c))
                    held[key] = c = new((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                return c;
            }));
        }
    }

    [Fact]
    public void The_flash_counter_used_by_these_tests_does_detect_flashing()
    {
        // The limiter allows slow pulses, so a 1 Hz pulse must be seen as about 1 cycle a second.
        var device = Run((t, _) => t.TotalSeconds % 1 < 0.5 ? RgbColor.White : RgbColor.Black);
        Assert.InRange(MaxCyclesPerSecond(device, 0, c => c.Brightness), 1, 2);
    }

    [Theory]
    [InlineData(400), InlineData(1000)]
    public void Full_change_is_faded(int fadeMs)
    {
        var device = Run((_, _) => RgbColor.White, 3, fade: TimeSpan.FromMilliseconds(fadeMs));
        var first = device.Frames.First(f => f.Colors[0].R > 0).Time;
        var full = device.Frames.First(f => f.Colors[0] == RgbColor.White).Time;
        Assert.InRange((full - first).TotalMilliseconds, fadeMs * 0.85, fadeMs * 1.3);
        byte previous = 0;
        foreach (var (_, colors) in device.Frames)
        {
            Assert.InRange(colors[0].R - previous, 0, 255 * 80 / fadeMs + 1);
            previous = colors[0].R;
        }
    }

    [Fact]
    public void Callers_cannot_ask_for_a_faster_fade_than_the_floor()
    {
        var device = Run((_, _) => RgbColor.White, 3, fade: TimeSpan.Zero);
        var first = device.Frames.First(f => f.Colors[0].R > 0).Time;
        var full = device.Frames.First(f => f.Colors[0] == RgbColor.White).Time;
        Assert.True((full - first).TotalMilliseconds >= 340);
    }

    [Theory]
    [InlineData(1, 33), InlineData(33, 33), InlineData(100, 100), InlineData(250, 250)]
    public void Frames_are_never_faster_than_the_device_allows(int deviceMs, int expectedMs)
    {
        var device = Run((_, _) => RgbColor.White, 3, deviceMs, stepMs: 1);
        Assert.True(device.Frames.Count > 2);
        foreach (var (a, b) in device.Frames.Zip(device.Frames.Skip(1)))
            Assert.True((b.Time - a.Time).TotalMilliseconds >= expectedMs);
    }

    [Fact]
    public void A_steady_request_is_reached_exactly()
    {
        var color = new RgbColor(13, 200, 77);
        Assert.Equal(color, Run((_, _) => color, 3).Frames[^1].Colors[5]);
    }

    [Fact]
    public void A_stall_does_not_cause_a_jump()
    {
        var time = new FakeTimeProvider();
        var limiter = new SafetyLimiter(1, TimeSpan.FromMilliseconds(33), time: time);
        limiter.SetAll(RgbColor.White);
        limiter.NextFrame();
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(limiter.NextFrame()!.Colors[0].R < 70);
    }

    [Fact]
    public void Nothing_is_sent_until_control_has_been_steady()
    {
        var time = new FakeTimeProvider();
        var device = new SimulatedLampDevice(time: time);
        using var session = new LightingSession(device, time: time);
        session.SetAll(RgbColor.White);
        for (int ms = 0; ms < 5000; ms += 10)
        {
            if (ms % 200 == 0) device.IsAvailable = !device.IsAvailable; // control flapping
            session.Tick();
            time.Advance(TimeSpan.FromMilliseconds(10));
        }
        Assert.Empty(device.Frames);

        device.IsAvailable = true;
        for (int ms = 0; ms < 1000; ms += 10) { session.Tick(); time.Advance(TimeSpan.FromMilliseconds(10)); }
        Assert.NotEmpty(device.Frames);
    }

    [Fact]
    public void Only_the_limiter_can_make_frames()
    {
        Assert.Empty(typeof(SafeFrame).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(SafetyLimiter).Assembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>());
    }

    [Fact]
    public void Simulated_laptop_has_16_lamps() => Assert.Equal(16, new SimulatedLampDevice().Lamps.Count);
}
