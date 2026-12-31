using System.Numerics;
using AuraWave.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using static AuraWave.App.LaptopRenderer;
using Color = Windows.UI.Color;

namespace AuraWave.App;

/// <summary>Draws a separate keyboard from above, with every key in its own color.</summary>
internal static class KeyboardRenderer
{
    private const float Rim = 7; // millimetres of case around the keys

    /// <summary>How big the keyboard is with its case, in millimetres.</summary>
    public static Vector2 Size(KeyboardLayout layout) => new Vector2(layout.Width, layout.Height) * (KeyboardLayout.KeyPitch * 1000) + new Vector2(2 * Rim);

    /// <summary>The largest place for the keyboard in an area.</summary>
    public static Rect Fit(Rect area, KeyboardLayout layout)
    {
        var size = Size(layout);
        double u = Math.Max(0, Math.Min(area.Width / size.X, area.Height / size.Y));
        return new(area.X + (area.Width - size.X * u) / 2, area.Y + (area.Height - size.Y * u) / 2, size.X * u, size.Y * u);
    }

    /// <summary>Where a key is on the screen, without the gap around it.</summary>
    public static Rect Place(Rect body, KeyboardLayout layout, Key k)
    {
        double u = body.Width / Size(layout).X, unit = KeyboardLayout.KeyPitch * 1000 * u;
        return new(body.X + Rim * u + k.X * unit, body.Y + Rim * u + k.Y * unit, k.Width * unit, unit);
    }

    public static Key? KeyAt(Rect body, KeyboardLayout layout, Point at) => layout.Keys.FirstOrDefault(k => Place(body, layout, k).Contains(at));

    /// <param name="names">Draws the names of the keys instead of a plain mark, and lets gray keys not glow.</param>
    public static void Draw(ICanvasResourceCreator device, CanvasDrawingSession ds, Rect body, KeyboardLayout layout, RgbColor[] lamps, string caption = "", bool names = false)
    {
        if (body.Width < 100) return;
        float x = (float)body.X, y = (float)body.Y, w = (float)body.Width, h = (float)body.Height;
        float u = w / Size(layout).X, gap = 1.9f * u;
        Rect Cap(Key k, float inset)
        {
            var p = Place(body, layout, k);
            return new(p.X + inset, p.Y + inset, p.Width - 2 * inset, p.Height - 2 * inset);
        }

        using var light = new CanvasCommandList(device);
        using (var s = light.CreateDrawingSession())
            for (int i = 0; i < layout.Keys.Count; i++) if (!names || Math.Max(lamps[i].G, lamps[i].B) > 120) s.FillRectangle(Cap(layout.Keys[i], 0), ToColor(lamps[i]));

        // Glow on the desk
        ds.Blend = CanvasBlend.Add;
        using (var spill = new GaussianBlurEffect { Source = light, BlurAmount = 16 * u, BorderMode = EffectBorderMode.Soft })
            ds.DrawImage(spill);
        ds.Blend = CanvasBlend.SourceOver;

        using (var metal = new CanvasLinearGradientBrush(device, Gray(36), Gray(20)) { StartPoint = new(x, y), EndPoint = new(x, y + h) })
            ds.FillRoundedRectangle(body, 7 * u, 7 * u, metal);
        ds.DrawRoundedRectangle(body, 7 * u, 7 * u, Color.FromArgb(70, 255, 255, 255), 1);

        // Light between the keys, then the caps with their lit legends
        using (var under = new GaussianBlurEffect { Source = light, BlurAmount = 1.6f * u, BorderMode = EffectBorderMode.Soft })
        using (ds.CreateLayer(1, body))
            ds.DrawImage(under);
        using var legend = new CanvasTextFormat { FontSize = Math.Max(5.2f * u, 7), HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center, WordWrapping = CanvasWordWrapping.NoWrap };
        for (int i = 0; i < layout.Keys.Count; i++)
        {
            var cap = Cap(layout.Keys[i], gap / 2);
            ds.FillRoundedRectangle(cap, 2.4f * u, 2.4f * u, Gray(15));
            if (names)
            {
                ds.DrawText(Short(layout.Keys[i].Name), cap, Lift(ToColor(lamps[i])), legend);
                continue;
            }
            float mark = Math.Min((float)cap.Width * 0.36f, 9 * u), cx = (float)(cap.X + cap.Width / 2), cy = (float)(cap.Y + cap.Height / 2);
            ds.DrawLine(cx - mark / 2, cy, cx + mark / 2, cy, Lift(ToColor(lamps[i])), Math.Max(1.8f * u, 1));
        }

        using var small = new CanvasTextFormat { FontSize = 12, HorizontalAlignment = CanvasHorizontalAlignment.Center };
        ds.DrawText(caption, new Vector2(x + w / 2, y + h + 8 * u), Color.FromArgb(255, 166, 171, 184), small);
    }

    private static string Short(string name) => name switch
    {
        "Left Shift" or "Right Shift" => "Shift", "Left Ctrl" or "Right Ctrl" => "Ctrl", "Left Alt" or "Right Alt" => "Alt", "Caps Lock" => "Caps",
        "Windows" => "Win", "Backspace" => "Back", "Delete" => "Del", "Insert" => "Ins", "Page Up" => "PgUp", "Page Down" => "PgDn",
        "Up" => "\u2191", "Down" => "\u2193", "Left" => "\u2190", "Right" => "\u2192", "Space" => "", _ => name,
    };
}
