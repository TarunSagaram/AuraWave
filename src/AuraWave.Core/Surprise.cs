namespace AuraWave.Core;

/// <summary>Random looks that always turn out well: a tried mix of effects with a random palette, direction and pace.</summary>
public static class Surprise
{
    public static Profile Make(Random random)
    {
        var pool = Palette.BuiltIn.Where(p => p.Name != "White").ToList();
        var colors = pool[random.Next(pool.Count)].Colors;
        float angle = random.Next(8) * 45, pace = 0.7f + 0.7f * random.NextSingle();
        Layer L(EffectKind effect, float speed, float scale) => new(effect) { Colors = colors, Speed = speed * pace, Scale = scale, Angle = angle };
        Layer Dim(EffectKind effect, float speed, float scale, float depth) => L(effect, speed, scale) with { Blend = BlendMode.Multiply, Depth = depth };
        Layer[] layers = random.Next(8) switch
        {
            0 => [L(EffectKind.Flow, 0.12f, 0.8f)],
            1 => [L(EffectKind.Noise, 0.14f, 1.4f), Dim(EffectKind.Wave, 0.12f, 0.9f, 0.75f)],
            2 => [L(EffectKind.Flow, 0.07f, 0.5f) with { Brightness = 0.45f }, L(EffectKind.Comet, 0.2f, 1) with { Blend = BlendMode.Add }],
            3 => [L(EffectKind.Gradient, 0.1f, 0.8f), Dim(EffectKind.Ripple, 0.25f, 1.2f, 0.85f)],
            4 => [L(EffectKind.Cycle, 0.08f, 1), Dim(EffectKind.Ripple, 0.2f, 1.6f, 0.7f)],
            5 => [L(EffectKind.Noise, 0.12f, 1) with { Region = LampRegion.Keyboard }, L(EffectKind.Flow, 0.16f, 0.9f) with { Region = LampRegion.Edge }],
            6 => [L(EffectKind.Gradient, 0.1f, 0.6f) with { Brightness = 0.5f }, L(EffectKind.Wave, 0.2f, 1) with { Blend = BlendMode.Add, Depth = 1 }],
            _ => [L(EffectKind.Flow, 0.1f, 0.6f), Dim(EffectKind.Flicker, 0.6f, 1.4f, 0.5f)],
        };
        return new Profile("", layers) { Softness = 0.15f };
    }
}
