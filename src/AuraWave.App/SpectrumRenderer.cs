using AuraWave.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Foundation;
using Color = Windows.UI.Color;

namespace AuraWave.App;

/// <summary>Bars for low to high pitch, mirrored so the bass meets in the middle, in the palette's colors.</summary>
internal sealed class SpectrumRenderer
{
    private const int Bars = SoundAnalyzer.SpectrumBars;
    private readonly float[] _shown = new float[Bars];
    private long _last = TimeProvider.System.GetTimestamp();

    public void Draw(ICanvasResourceCreator device, CanvasDrawingSession ds, float w, float h, SoundFrame sound, MusicSettings settings)
    {
        float dt = (float)Math.Min(TimeProvider.System.GetElapsedTime(_last).TotalSeconds, 0.1);
        _last = TimeProvider.System.GetTimestamp();
        var palette = Palette.Find(settings.Palette, settings.PaletteColors);
        float step = w / (2 * Bars), bar = Math.Max(step * 0.62f, 1.5f);

        using var bars = new CanvasCommandList(device);
        using (var s = bars.CreateDrawingSession())
            for (int i = 0; i < Bars; i++)
            {
                float target = Math.Min(sound.Spectrum[i] * settings.Sensitivity, 1);
                _shown[i] += (target - _shown[i]) * (1 - MathF.Exp(-dt / (target > _shown[i] ? 0.05f : 0.3f)));
                float height = 4 + (h - 14) * _shown[i];
                var c = palette.At(i / (float)Bars * 0.85f);
                var color = Color.FromArgb((byte)(110 + 145 * _shown[i]), c.R, c.G, c.B);
                float offset = (i + 0.5f) * step;
                foreach (float x in new[] { w / 2 - offset, w / 2 + offset })
                    s.FillRoundedRectangle(new Rect(x - bar / 2, (h - height) / 2, bar, height), bar / 2, bar / 2, color);
            }
        using var glow = new GaussianBlurEffect { Source = bars, BlurAmount = 7, BorderMode = EffectBorderMode.Soft };
        ds.DrawImage(glow);
        ds.DrawImage(bars);
    }
}
