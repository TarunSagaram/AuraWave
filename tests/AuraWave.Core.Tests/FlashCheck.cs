using AuraWave.Core;

namespace AuraWave.Core.Tests;

/// <summary>Counts visible flashes in recorded frames, independently of the limiter.</summary>
internal static class FlashCheck
{
    private const double VisibleSwing = 25.5; // 10% of full brightness

    /// <summary>
    /// Written separately from the limiter: finds each point where the signal turned around by a visible
    /// amount, then returns the most bright-dark-bright (or dark-bright-dark) cycles in any one second.
    /// </summary>
    public static int MaxCyclesPerSecond(IReadOnlyList<(TimeSpan Time, RgbColor[] Colors)> frames, int lamp, Func<RgbColor, double> signal)
    {
        var turns = new List<TimeSpan>();
        double lo = 0, hi = 0;
        TimeSpan loAt = default, hiAt = default;
        int dir = 0;
        foreach (var (time, colors) in frames)
        {
            double v = signal(colors[lamp]);
            if (v > hi) (hi, hiAt) = (v, time);
            if (v < lo) (lo, loAt) = (v, time);
            if (dir <= 0 && v - lo >= VisibleSwing) { if (dir < 0) turns.Add(loAt); dir = 1; (hi, hiAt) = (v, time); }
            else if (dir >= 0 && hi - v >= VisibleSwing) { turns.Add(hiAt); dir = -1; (lo, loAt) = (v, time); }
        }
        int most = 0;
        for (int i = 0; i < turns.Count; i++)
        {
            int inWindow = turns.Skip(i).TakeWhile(t => t - turns[i] <= TimeSpan.FromSeconds(1)).Count();
            most = Math.Max(most, (inWindow - 1) / 2);
        }
        return most;
    }

    public static void AssertNoFlashing(SimulatedLampDevice device) => AssertNoFlashing(device.Frames);

    public static int MaxCyclesPerSecond(SimulatedLampDevice device, int lamp, Func<RgbColor, double> signal) =>
        MaxCyclesPerSecond(device.Frames, lamp, signal);

    public static void AssertNoFlashing(IReadOnlyList<(TimeSpan Time, RgbColor[] Colors)> frames)
    {
        Assert.NotEmpty(frames);
        for (int lamp = 0; lamp < frames[0].Colors.Length; lamp++)
        {
            Assert.InRange(MaxCyclesPerSecond(frames, lamp, c => c.Brightness), 0, 3);
            Assert.InRange(MaxCyclesPerSecond(frames, lamp, c => c.R), 0, 3);
            Assert.InRange(MaxCyclesPerSecond(frames, lamp, c => c.G), 0, 3);
            Assert.InRange(MaxCyclesPerSecond(frames, lamp, c => c.B), 0, 3);
        }
    }
}
