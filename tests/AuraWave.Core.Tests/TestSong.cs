namespace AuraWave.Core.Tests;

/// <summary>A made-up song with drums, bass, chords and a tune, pressed loud like a real recording. Same samples every time.</summary>
internal static class TestSong
{
    public const double Bpm = 124, Beat = 60 / Bpm;
    public const double Breakdown = 16 * 2 * Beat, Build = 24 * 2 * Beat, Drop = 32 * 2 * Beat, End = 60 * 2 * Beat;

    private static readonly double[] Roots = [55, 43.65, 65.41, 49]; // A F C G

    public static (float Left, float Right) At(double t)
    {
        double beat = t / Beat, inBeat = t % Beat, inHalf = t % (Beat / 2);
        double root = Roots[(int)(beat / 8) % 4];
        bool verse = t < Breakdown, quiet = t >= Breakdown && t < Build, build = t >= Build && t < Drop, drop = t >= Drop;

        double kick = (verse && (int)beat % 2 == 0) || drop ? Math.Exp(-inBeat / 0.09) * Math.Sin(Math.Tau * (50 * inBeat + 2.2 * (1 - Math.Exp(-inBeat / 0.03)))) : 0;
        double snareAge = (t + 0) % (2 * Beat) - Beat;
        double snare = (verse || drop) && snareAge >= 0 ? Math.Exp(-snareAge / 0.07) * (0.7 * Noise(t) + 0.3 * Math.Sin(Math.Tau * 190 * t)) : 0;
        double hat = verse || drop ? Math.Exp(-inHalf / 0.025) * Noise(t * 1.7 + 5) * (drop ? 0.35 : 0.2) : 0;
        double duck = drop ? Math.Min(1, 0.25 + inBeat / 0.28) : 1; // the bass and chords dip under each kick
        double bass = verse || drop ? (Math.Sin(Math.Tau * root * t) + 0.35 * Math.Sin(Math.Tau * 2 * root * t)) * (drop ? 0.55 : 0.35) * duck : 0;
        double chord = 0;
        foreach (double ratio in new[] { 4, 4.76, 5.99, 8 })
            chord += Math.Sin(Math.Tau * root * ratio * t) + (drop ? 0.5 * Math.Sin(Math.Tau * root * ratio * 2.01 * t) + 0.3 * Math.Sin(Math.Tau * root * ratio * 5.03 * t) : 0);
        chord *= (quiet ? 0.035 : drop ? 0.075 : 0.05) * duck;
        double[] steps = [8, 9.51, 11.99, 9.51, 16, 11.99, 9.51, 8];
        double note = steps[(int)(beat * 2) % 8] * root;
        double tune = Math.Exp(-inHalf / 0.15) * Math.Sin(Math.Tau * note * t) * (quiet ? 0.05 : 0.14);
        double side = 0.5 + 0.35 * Math.Sin(Math.Tau * beat / 16);
        double roll = 0;
        if (build)
        {
            double far = (t - Build) / (Drop - Build), step = far < 0.5 ? Beat : far < 0.8 ? Beat / 2 : Beat / 4;
            roll = Math.Exp(-(t % step) / 0.05) * Noise(t) * (0.15 + 0.4 * far) + 0.2 * far * far * Noise(t * 1.3 + 9);
        }
        double both = 0.95 * kick + 0.45 * snare + hat + bass + chord + roll;
        return (Press(both + 1.4 * tune * (1 - side)), Press(both + 1.4 * tune * side));
    }

    private static float Press(double v) => (float)(0.9 * Math.Tanh(1.5 * v));

    private static double Noise(double t)
    {
        uint h = unchecked((uint)(long)(t * 48000) * 2654435761u);
        h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
        return h / (double)uint.MaxValue * 2 - 1;
    }
}
