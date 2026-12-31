using System.Numerics;
using AuraWave.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Windows.Foundation;
using Color = Windows.UI.Color;

namespace AuraWave.App;

/// <summary>
/// Draws the laptop from above, back edge at the top. Lamps 0 to 3 are the keyboard zones and the other
/// twelve sit in threes at the corners, as Windows reports them.
/// </summary>
internal sealed class LaptopRenderer
{
    private static readonly int[] BackLeft = [5, 7, 9], BackRight = [4, 6, 8], FrontLeft = [11, 13, 15], FrontRight = [10, 12, 14];

    // Key widths per row, in units of one key. Each row adds up to 15.
    private static readonly float[][] Rows =
    [
        [1, .5f, 1, 1, 1, 1, .5f, 1, 1, 1, 1, .5f, 1, 1, 1, 1, .5f],
        [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2],
        [1.5f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5f],
        [1.8f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.2f],
        [2.3f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.7f],
        [1.3f, 1, 1, 1.2f, 5, 1.2f, 1, 1.3f, 1, 1],
    ];

    public void Draw(ICanvasResourceCreator device, CanvasDrawingSession ds, Rect area, RgbColor[] lamps)
    {
        var body = Fit(area);
        if (body.IsEmpty) return;
        float x = (float)body.X, y = (float)body.Y, w = (float)body.Width, h = (float)body.Height, u = w / 360;

        Color bl = Average(lamps, BackLeft), br = Average(lamps, BackRight), fl = Average(lamps, FrontLeft), fr = Average(lamps, FrontRight);

        // Light spilling onto the desk: a wide soft pool, then a tighter one hugging the case.
        using (var spill = new CanvasCommandList(device))
        {
            using (var s = spill.CreateDrawingSession())
            {
                Bar(s, new(x, y + h), new(x + w, y + h), fl, fr, 26 * u);
                Bar(s, new(x, y), new(x + w, y), bl, br, 14 * u);
                Bar(s, new(x, y), new(x, y + h), bl, fl, 16 * u);
                Bar(s, new(x + w, y), new(x + w, y + h), br, fr, 16 * u);
            }
            ds.Blend = CanvasBlend.Add;
            using var wide = new GaussianBlurEffect { Source = spill, BlurAmount = 30 * u, BorderMode = EffectBorderMode.Soft };
            using var tight = new GaussianBlurEffect { Source = spill, BlurAmount = 9 * u, BorderMode = EffectBorderMode.Soft };
            ds.DrawImage(wide);
            ds.DrawImage(tight);
            ds.Blend = CanvasBlend.SourceOver;
        }

        // Case
        using (var metal = new CanvasLinearGradientBrush(device, Gray(38), Gray(20)) { StartPoint = new(x, y), EndPoint = new(x, y + h) })
            ds.FillRoundedRectangle(body, 12 * u, 12 * u, metal);
        ds.DrawRoundedRectangle(body, 12 * u, 12 * u, Color.FromArgb(70, 255, 255, 255), 1);

        // The strips themselves, brightest at the corners where the lamps are.
        Bar(ds, new(x + 14 * u, y + h - 1.5f * u), new(x + w - 14 * u, y + h - 1.5f * u), Lift(fl), Lift(fr), 3 * u);

        DrawKeyboard(device, ds, new Vector2(x + 22 * u, y + 44 * u), w - 44 * u, 112 * u, u, lamps);

        // Power button, touchpad
        ds.FillRoundedRectangle(new Rect(x + w / 2 - 11 * u, y + 20 * u, 22 * u, 10 * u), 5 * u, 5 * u, Gray(14));
        var pad = new Rect(x + w / 2 - 62 * u, y + 172 * u, 124 * u, 76 * u);
        ds.FillRoundedRectangle(pad, 5 * u, 5 * u, Gray(17));
        ds.DrawRoundedRectangle(pad, 5 * u, 5 * u, Color.FromArgb(40, 255, 255, 255), 1);
    }

    /// <summary>Where the 360 x 265 mm laptop goes, with room around it for the glow. Empty if there is no space.</summary>
    private static Rect Fit(Rect area)
    {
        double w = Math.Min(area.Width - 150, (area.Height - 100) * 360 / 265);
        if (w < 120) return Rect.Empty;
        double h = w * 265 / 360;
        return new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2 + 12, w, h);
    }

    /// <summary>Where to click for one light: its keyboard zone, or a round spot at the edge. The three lights of a corner are drawn further apart than they are.</summary>
    public static Rect Spot(Rect area, LampInfo lamp)
    {
        var body = Fit(area);
        if (body.IsEmpty) return body;
        double u = body.Width / 360;
        if (lamp.Purposes.Contains("Control"))
        {
            double zone = (body.Width - 44 * u) / 4;
            return new(body.X + 22 * u + zone * lamp.Index + 2 * u, body.Y + 46 * u, zone - 4 * u, 108 * u);
        }
        double size = Math.Max(20 * u, 24), x = Spread(lamp.Position.X * 1000, 360), y = Spread(lamp.Position.Y * 1000, 265);
        return new(body.X + x * u - size / 2, body.Y + y * u - size / 2, size, size);

        static double Spread(double mm, double end) => mm < 1 ? 0 : mm < end / 2 ? 30 : mm < end - 1 ? end - 30 : end;
    }

    private static void DrawKeyboard(ICanvasResourceCreator device, CanvasDrawingSession ds, Vector2 at, float w, float h, float u, RgbColor[] lamps)
    {
        var well = new Rect(at.X, at.Y, w, h);
        using var clip = CanvasGeometry.CreateRoundedRectangle(device, well, 6 * u, 6 * u);
        using var zones = ZoneBrush(device, at.X, w, lamps, 1);

        // Light leaving the well onto the case around it
        using (var glow = new CanvasCommandList(device))
        {
            using (var g = glow.CreateDrawingSession()) g.FillGeometry(clip, zones);
            using var blur = new GaussianBlurEffect { Source = glow, BlurAmount = 9 * u, BorderMode = EffectBorderMode.Soft };
            var bounds = blur.GetBounds(ds);
            ds.DrawImage(blur, (float)bounds.X, (float)bounds.Y, bounds, 0.45f);
        }
        ds.FillGeometry(clip, Gray(8));
        zones.Opacity = 0.75f;
        ds.FillGeometry(clip, zones);

        using var legends = ZoneBrush(device, at.X, w, lamps.Select(LiftRgb).ToArray(), 1);
        float unit = (w - 8 * u) / 15, rowH = (h - 8 * u) / 5.6f, gap = 1.7f * u;
        float y = at.Y + 4 * u;
        for (int r = 0; r < Rows.Length; r++)
        {
            float height = r == 0 ? rowH * 0.6f : rowH;
            float x = at.X + 4 * u, stretch = 15 / Rows[r].Sum();
            foreach (float units in Rows[r])
            {
                float kw = units * unit * stretch;
                bool isGap = units == 0.5f;
                if (!isGap)
                {
                    var key = new Rect(x + gap / 2, y + gap / 2, kw - gap, height - gap);
                    ds.FillRoundedRectangle(key, 2.4f * u, 2.4f * u, Gray(15));
                    // The lit legend on the key cap
                    float mark = Math.Min(kw * 0.3f, 7 * u), thick = Math.Max(1.4f * u, 1);
                    float cx = x + kw / 2, cy = y + height / 2;
                    ds.DrawLine(cx - mark / 2, cy, cx + mark / 2, cy, legends, thick);
                }
                x += kw;
            }
            y += height;
        }
    }

    /// <summary>Small version for the gallery: a glowing keyboard strip over the edge light.</summary>
    public static void DrawCard(ICanvasResourceCreator device, CanvasDrawingSession ds, Vector2 size, RgbColor[] lamps)
    {
        Color bl = Average(lamps, BackLeft), br = Average(lamps, BackRight), fl = Average(lamps, FrontLeft), fr = Average(lamps, FrontRight);
        using var scene = new CanvasCommandList(device);
        using (var s = scene.CreateDrawingSession())
        {
            s.FillRectangle(0, 0, size.X, size.Y, Gray(10)); // full-size base, so the blur has no visible end
            using var zones = ZoneBrush(device, 0, size.X, lamps, 1);
            s.FillRectangle(0, size.Y * 0.12f, size.X, size.Y * 0.4f, zones);
            Bar(s, new(0, 0), new(size.X, 0), bl, br, size.Y * 0.12f);
            Bar(s, new(0, size.Y * 0.72f), new(size.X, size.Y * 0.72f), fl, fr, size.Y * 0.1f);
        }
        using var blur = new GaussianBlurEffect { Source = scene, BlurAmount = size.Y * 0.09f, BorderMode = EffectBorderMode.Hard };
        ds.DrawImage(blur);
        // Darken the bottom so the name stays readable over any color.
        using var shade = new CanvasLinearGradientBrush(device, Color.FromArgb(0, 8, 9, 13), Color.FromArgb(235, 8, 9, 13)) { StartPoint = new(0, size.Y * 0.35f), EndPoint = new(0, size.Y * 0.85f) };
        ds.FillRectangle(0, 0, size.X, size.Y, shade);
    }

    private static CanvasLinearGradientBrush ZoneBrush(ICanvasResourceCreator device, float x, float w, RgbColor[] lamps, float opacity)
    {
        var stops = new CanvasGradientStop[4];
        for (int i = 0; i < 4; i++) stops[i] = new(0.125f + 0.25f * i, ToColor(lamps[i]));
        return new(device, stops) { StartPoint = new(x, 0), EndPoint = new(x + w, 0), Opacity = opacity };
    }

    /// <summary>A strip lit from both ends, dimmer in the middle.</summary>
    private static void Bar(CanvasDrawingSession ds, Vector2 a, Vector2 b, Color ca, Color cb, float thickness)
    {
        CanvasGradientStop[] stops = [new(0, ca), new(0.22f, ca), new(0.5f, Scale(Mix(ca, cb), 0.7f)), new(0.78f, cb), new(1, cb)];
        using var brush = new CanvasLinearGradientBrush(ds, stops) { StartPoint = a, EndPoint = b };
        using var round = new CanvasStrokeStyle { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
        ds.DrawLine(a, b, brush, thickness, round);
    }

    private static Color Average(RgbColor[] lamps, int[] group) => Color.FromArgb(255,
        (byte)group.Average(i => lamps[i].R), (byte)group.Average(i => lamps[i].G), (byte)group.Average(i => lamps[i].B));

    private static Color ToColor(RgbColor c) => Color.FromArgb(255, c.R, c.G, c.B);
    private static Color Gray(byte v) => Color.FromArgb(255, v, v, (byte)(v * 1.15f));
    private static Color Mix(Color a, Color b) => Color.FromArgb(255, (byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));
    private static Color Scale(Color c, float k) => Color.FromArgb(255, (byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

    private static RgbColor LiftRgb(RgbColor c)
    {
        var lifted = Lift(ToColor(c));
        return new(lifted.R, lifted.G, lifted.B);
    }

    /// <summary>A bright light looks almost white at its core.</summary>
    private static Color Lift(Color c)
    {
        float k = 0.35f * Math.Max(c.R, Math.Max(c.G, c.B)) / 255f;
        return Color.FromArgb(255, (byte)(c.R + (255 - c.R) * k), (byte)(c.G + (255 - c.G) * k), (byte)(c.B + (255 - c.B) * k));
    }
}
