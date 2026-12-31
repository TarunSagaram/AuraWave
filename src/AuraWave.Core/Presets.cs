namespace AuraWave.Core;

public static class Presets
{
    public static IReadOnlyList<Profile> All { get; } =
    [
        Make("Aurora", "Calm", "Slow curtains of green and violet", "Aurora", 0.4f,
            new Layer(EffectKind.Noise) { Scale = 1.3f, Speed = 0.1f, Offset = 0.4f },
            new Layer(EffectKind.Wave) { Blend = BlendMode.Multiply, Scale = 0.8f, Speed = 0.07f, Angle = 35, Depth = 0.6f }),
        Make("Deep Ocean", "Calm", "Blue water, far below the surface", "Ocean", 0.5f,
            new Layer(EffectKind.Noise) { Scale = 0.9f, Speed = 0.09f },
            new Layer(EffectKind.Breathe) { Blend = BlendMode.Multiply, Speed = 0.07f, Depth = 0.35f }),
        Make("Candlelight", "Calm", "A warm flame that never quite settles", "Candle", 0.5f,
            new Layer(EffectKind.Noise) { Scale = 0.6f, Speed = 0.25f },
            new Layer(EffectKind.Flicker) { Blend = BlendMode.Multiply, Scale = 0.7f, Speed = 1.1f, Depth = 0.55f }),
        Make("Sakura", "Calm", "Drifting petals in soft pink", "Sakura", 0.4f,
            new Layer(EffectKind.Flow) { Scale = 0.6f, Speed = 0.05f, Angle = 25 },
            new Layer(EffectKind.Breathe) { Blend = BlendMode.Multiply, Speed = 0.11f, Depth = 0.3f }),
        Make("Synthwave", "Vivid", "Hot pink fading into electric blue", "Synthwave", 0.2f,
            new Layer(EffectKind.Flow) { Scale = 0.55f, Speed = 0.07f }),
        Make("Neon Tokyo", "Vivid", "Shop signs reflected in the rain", "Neon", 0.1f,
            new Layer(EffectKind.Noise) { Scale = 2.2f, Speed = 0.12f },
            new Layer(EffectKind.Comet) { Blend = BlendMode.Add, Speed = 0.13f, Scale = 1, Offset = 0.25f, Opacity = 0.6f }),
        Make("Sunset Drive", "Vivid", "Orange to violet, one long evening", "Sunset", 0.3f,
            new Layer(EffectKind.Flow) { Scale = 0.45f, Speed = 0.05f, Angle = 60 }),
        Make("Rainbow Flow", "Vivid", "Every color, always moving", "Rainbow", 0.1f,
            new Layer(EffectKind.Flow) { Scale = 0.9f, Speed = 0.14f }),
        Make("Lava", "Nature", "Molten rock, glowing and cooling", "Lava", 0.3f,
            new Layer(EffectKind.Noise) { Scale = 1.6f, Speed = 0.17f },
            new Layer(EffectKind.Flicker) { Blend = BlendMode.Multiply, Scale = 1.8f, Speed = 0.4f, Depth = 0.7f }),
        Make("Ocean Waves", "Nature", "Swells rolling from side to side", "Ocean", 0.3f,
            new Layer(EffectKind.Gradient) { Scale = 0.5f, Offset = 0.3f },
            new Layer(EffectKind.Wave) { Blend = BlendMode.Multiply, Scale = 0.9f, Speed = 0.22f, Angle = 15, Depth = 0.85f }),
        Make("Comet", "Gaming", "One bright streak on a dark sky", "Aurora", 0.1f,
            new Layer(EffectKind.Gradient) { Scale = 0.5f, Opacity = 0.05f, Offset = 0.5f },
            new Layer(EffectKind.Comet) { Blend = BlendMode.Add, Speed = 0.18f, Scale = 1 }),
        Make("Clean White", "Useful", "Steady light for working", "White", 0,
            new Layer(EffectKind.Solid)),
    ];

    private static Profile Make(string name, string collection, string description, string palette, float softness, params Layer[] layers) =>
        new(name, layers) { Collection = collection, Description = description, Palette = palette, Softness = softness };
}
