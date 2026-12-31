namespace AuraWave.Core;

/// <summary>What the music is doing right now. Levels run from 0 to 1, relative to how loud the music has been lately.</summary>
public sealed record SoundFrame
{
    public static readonly SoundFrame Silence = new();

    public float Bass { get; init; }
    public float LowMid { get; init; }
    public float HighMid { get; init; }
    public float Treble { get; init; }
    public float Energy { get; init; }
    public float Left { get; init; }
    public float Right { get; init; }
    /// <summary>Goes up by one on every beat.</summary>
    public int Beats { get; init; }
    public bool IsSilent { get; init; } = true;
    /// <summary>Low to high pitch, for drawing.</summary>
    public IReadOnlyList<float> Spectrum { get; init; } = new float[SoundAnalyzer.SpectrumBars];

    public float Band(int i) => i switch { 0 => Bass, 1 => LowMid, 2 => HighMid, _ => Treble };
}

/// <summary>
/// Turns stereo sound into levels and beats. Works only on the last few milliseconds in memory and keeps no audio.
/// Feed it from one thread; <see cref="Latest"/> may be read from any.
/// </summary>
public sealed class SoundAnalyzer
{
    public const int SpectrumBars = 48;
    /// <summary>At most about 3 beats a second, so a beat can always be shown as a full, gentle swell.</summary>
    public static readonly TimeSpan MinBeatInterval = TimeSpan.FromMilliseconds(320);

    private const int Size = 2048, Hop = 1024;
    private const float SilenceLevel = 0.0004f; // about -68 dB
    private static readonly float[] BandEdges = [30, 150, 800, 4000, 14000];

    private readonly int _sampleRate;
    private readonly float[] _left = new float[Size], _right = new float[Size], _window = new float[Size];
    private readonly float[] _re = new float[Size], _im = new float[Size], _power = new float[Size / 2];
    private readonly float[] _bandPeaks = new float[4], _bars = new float[SpectrumBars];
    private readonly int[] _barEdges = new int[SpectrumBars + 1];
    private int _write, _sinceHop, _beats;
    private float _loudPeak, _barPeak, _bassAverage;
    private bool _bassWasHigh;
    private double _time, _lastBeat = -10, _lastSound = -10;
    private volatile SoundFrame _latest = SoundFrame.Silence;

    public SoundAnalyzer(int sampleRate = 48000)
    {
        _sampleRate = sampleRate;
        for (int i = 0; i < Size; i++) _window[i] = 0.5f - 0.5f * MathF.Cos(MathF.Tau * i / Size);
        for (int i = 0; i <= SpectrumBars; i++)
        {
            int bin = (int)(40 * MathF.Pow(14000f / 40, i / (float)SpectrumBars) * Size / sampleRate);
            _barEdges[i] = i == 0 ? Math.Max(bin, 1) : Math.Max(bin, _barEdges[i - 1] + 1); // at least one bin each
        }
    }

    public SoundFrame Latest => _latest;

    /// <param name="stereo">Left and right samples in turn.</param>
    public void Push(ReadOnlySpan<float> stereo)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2) Push(stereo[i], stereo[i + 1]);
    }

    /// <summary>Windows sends nothing at all while nothing plays, so the caller fills the gap with this.</summary>
    public void PushSilence(int frames)
    {
        for (int i = 0; i < frames; i++) Push(0, 0);
    }

    private void Push(float left, float right)
    {
        _left[_write] = float.IsFinite(left) ? Math.Clamp(left, -4, 4) : 0;
        _right[_write] = float.IsFinite(right) ? Math.Clamp(right, -4, 4) : 0;
        _write = (_write + 1) % Size;
        if (++_sinceHop < Hop) return;
        _sinceHop = 0;
        Analyze();
    }

    private void Analyze()
    {
        float dt = Hop / (float)_sampleRate;
        _time += dt;

        // Left and right are transformed together, one as the real part and one as the imaginary part.
        float sumLeft = 0, sumRight = 0;
        for (int i = 0; i < Size; i++)
        {
            int from = (_write + i) % Size;
            float l = _left[from], r = _right[from];
            if (i >= Size - Hop) { sumLeft += l * l; sumRight += r * r; }
            _re[i] = l * _window[i];
            _im[i] = r * _window[i];
        }
        float left = MathF.Sqrt(sumLeft / Hop), right = MathF.Sqrt(sumRight / Hop), loud = MathF.Max(left, right);
        if (loud > SilenceLevel) _lastSound = _time;
        if (_time - _lastSound > 1.5)
        {
            // Forget the old loudness, so the next song is judged afresh.
            Array.Clear(_bandPeaks);
            (_loudPeak, _barPeak, _bassAverage, _bassWasHigh) = (0, 0, 0, false);
            _latest = SoundFrame.Silence with { Beats = _beats };
            return;
        }

        Fourier.Transform(_re, _im);
        for (int k = 1; k < Size / 2; k++)
            _power[k] = (_re[k] * _re[k] + _im[k] * _im[k] + _re[Size - k] * _re[Size - k] + _im[Size - k] * _im[Size - k]) / (Size * (float)Size);

        // Automatic gain: everything is measured against its own recent peak, which fades over some seconds.
        float fade = MathF.Exp(-dt / 6);
        Span<float> bands = stackalloc float[4];
        float highest = 0;
        for (int b = 0; b < 4; b++)
        {
            int from = Math.Max(1, (int)MathF.Round(BandEdges[b] * Size / _sampleRate)), to = Math.Min(Size / 2, (int)MathF.Round(BandEdges[b + 1] * Size / _sampleRate));
            float sum = 0;
            for (int k = from; k < to; k++) sum += _power[k];
            bands[b] = MathF.Sqrt(sum);
            _bandPeaks[b] = Math.Max(bands[b], _bandPeaks[b] * fade);
            highest = Math.Max(highest, _bandPeaks[b]);
        }
        // A band with next to nothing in it must not be blown up to full.
        for (int b = 0; b < 4; b++) bands[b] = Level(bands[b], Math.Max(_bandPeaks[b], highest * 0.12f));
        _loudPeak = Math.Max(loud, _loudPeak * fade);

        float barHighest = 0;
        for (int i = 0; i < SpectrumBars; i++)
        {
            float top = 0;
            for (int k = _barEdges[i]; k < Math.Min(_barEdges[i + 1], Size / 2); k++) top = Math.Max(top, _power[k]);
            _bars[i] = MathF.Sqrt(top) * MathF.Sqrt(1 + i * 0.35f); // music gets weaker as pitch rises
            barHighest = Math.Max(barHighest, _bars[i]);
        }
        _barPeak = Math.Max(barHighest, _barPeak * fade);

        FindBeat(bands[0], dt);
        _latest = new SoundFrame
        {
            Bass = bands[0], LowMid = bands[1], HighMid = bands[2], Treble = bands[3],
            Energy = Level(MathF.Sqrt((left * left + right * right) / 2), _loudPeak),
            Left = Level(left, _loudPeak), Right = Level(right, _loudPeak),
            Beats = _beats, IsSilent = false,
            Spectrum = _bars.Select(v => MathF.Pow(Level(v, _barPeak), 0.7f)).ToArray(),
        };
    }

    /// <summary>A beat is the moment the bass jumps clearly above its own recent average.</summary>
    private void FindBeat(float bass, float dt)
    {
        bool high = bass > 0.35f && bass > _bassAverage * 1.35f;
        if (high && !_bassWasHigh && _time - _lastBeat >= MinBeatInterval.TotalSeconds)
        {
            _beats++;
            _lastBeat = _time;
        }
        _bassWasHigh = high;
        _bassAverage += (bass - _bassAverage) * (1 - MathF.Exp(-dt / 0.6f));
    }

    private static float Level(float value, float peak) => peak <= 1e-7f ? 0 : Math.Clamp(value / peak, 0, 1);
}

internal static class Fourier
{
    /// <summary>In-place fast Fourier transform. The length must be a power of two.</summary>
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int length = 2; length <= n; length <<= 1)
        {
            int half = length / 2;
            var (stepSin, stepCos) = Math.SinCos(-Math.Tau / length);
            double cos = 1, sin = 0;
            for (int k = 0; k < half; k++)
            {
                float c = (float)cos, s = (float)sin;
                for (int a = k; a < n; a += length)
                {
                    int b = a + half;
                    float x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                    (re[b], im[b]) = (re[a] - x, im[a] - y);
                    re[a] += x;
                    im[a] += y;
                }
                (cos, sin) = (cos * stepCos - sin * stepSin, cos * stepSin + sin * stepCos);
            }
        }
    }
}
