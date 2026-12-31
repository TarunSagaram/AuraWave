using AuraWave.Core;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AuraWave.App;

// The easy side of Create: an effect, colors and a place. It edits the same look as the layers do.
public sealed partial class MainWindow
{
    private readonly List<CanvasControl> _effectCards = [];
    private readonly Random _random = new();
    private ColorRow _simpleColors = null!;

    private void SetUpSimple()
    {
        _simpleColors = new ColorRow((Style)Root.Resources["IconButton"]);
        _simpleColors.Changed += () => UseSimpleColors(_simpleColors.Colors, "colors");
        SimpleColors.Child = _simpleColors;
        // Two of the effects stand still and differ only in fine control, so one is enough here.
        foreach (var effect in Effects.Where(e => e.Kind != EffectKind.Gradient))
        {
            var canvas = MakePresetCanvas(() => _edit.Current with { Layers = LayersFor(effect.Kind, SimpleLookColors, null), Speed = 1.4f, Brightness = 1 });
            _effectCards.Add(canvas);
            var card = MakeCardItem(canvas, effect.Name, effect.Name);
            ((Border)card.Content).Height = 54;
            ((TextBlock)((Grid)((Border)card.Content).Child).Children[1]).Margin = new(8, 0, 0, 3);
            card.Margin = new(0, 0, 6, 6);
            SimpleEffects.Items.Add(card);
        }
        ShowSimple();
    }

    /// <summary>The layers that carry the look's colors, rather than darken what is below them.</summary>
    private IEnumerable<Layer> Colorful => _edit.Current.Layers.Where(l => l.Blend != BlendMode.Multiply);
    private IReadOnlyList<RgbColor> SimpleLookColors => (Colorful.LastOrDefault() ?? _edit.Current.Layers[^1]).Colors!;

    private static Layer[] LayersFor(EffectKind kind, IReadOnlyList<RgbColor> colors, IReadOnlyList<int>? lamps)
    {
        var e = Effects.First(x => x.Kind == kind);
        var layer = new Layer(kind) { Speed = e.Speed, Scale = e.Scale, Depth = e.Depth, Colors = colors, Lamps = lamps };
        // A comet needs a sky: a faint wash of the same colors, so the rest isn't black.
        return kind == EffectKind.Comet
            ? [new Layer(EffectKind.Gradient) { Colors = colors, Scale = 0.6f, Brightness = 0.35f, Lamps = lamps }, layer with { Blend = BlendMode.Add }]
            : [layer];
    }

    private void ChangeLook(Profile look, string? key = null)
    {
        _edit.Change(look, key);
        if (key is null) Rebuild();
        else
        {
            _player.Play(look, crossfade: false);
            ShowHistory();
        }
    }

    private void OnSimpleEffect(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || SimpleEffects.SelectedIndex < 0) return;
        ChangeLook(_edit.Current with { Layers = LayersFor(Effects[SimpleEffects.SelectedIndex].Kind, SimpleLookColors, SimpleLights()) });
    }

    private void UseSimpleColors(IReadOnlyList<RgbColor> colors) => UseSimpleColors(colors, null);

    private void UseSimpleColors(IReadOnlyList<RgbColor> colors, string? key) =>
        ChangeLook(_edit.Current with { Layers = _edit.Current.Layers.Select(l => l.Blend == BlendMode.Multiply ? l : l with { Colors = colors }).ToArray() }, key);

    private void UseSimpleLights(int[] lamps) =>
        ChangeLook(_edit.Current with { Layers = _edit.Current.Layers.Select(l => l with { Region = LampRegion.All, Lamps = lamps.Length == _device.Lamps.Count ? null : lamps }).ToArray() });

    /// <summary>The lights any layer covers. Null means all of them.</summary>
    private int[]? SimpleLights()
    {
        int[] lit = _device.Lamps.Where(l => Colorful.Any(x => x.Covers(l.Index, IsKey(l)))).Select(l => l.Index).ToArray();
        return lit.Length == _device.Lamps.Count ? null : lit;
    }

    private static bool IsKey(LampInfo lamp) => lamp.Purposes.Contains("Control");

    private (ToggleButton Button, int[] Lamps)[] Places()
    {
        int[] Where(Func<LampInfo, bool> pick) => _device.Lamps.Where(pick).Select(l => l.Index).ToArray();
        return
        [
            (WhereAll, Where(_ => true)), (WhereKeys, Where(IsKey)), (WhereBar, Where(l => !IsKey(l))),
            (WhereLeft, Where(l => l.Position.X < 0.18f)), (WhereRight, Where(l => l.Position.X >= 0.18f)),
        ];
    }

    private void OnWhere(object sender, RoutedEventArgs e) => UseSimpleLights(Places().First(p => ReferenceEquals(p.Button, sender)).Lamps);

    private void OnSurprise(object sender, RoutedEventArgs e)
    {
        _layer = 0;
        ChangeLook(Surprise.Make(_random) with { Brightness = _edit.Current.Brightness, KeyColors = _edit.Current.KeyColors });
    }

    private void OnSimpleTuned(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loadingControls || _simpleColors is null) return;
        ChangeLook(_edit.Current with { Speed = (float)SimpleSpeed.Value, Brightness = (float)SimpleBrightness.Value / 100 }, ((Slider)sender).Name);
    }

    private void OnSimpleEffectsSize(object sender, SizeChangedEventArgs e)
    {
        if (SimpleEffects.ItemsPanelRoot is ItemsWrapGrid grid) grid.ItemWidth = Math.Floor((e.NewSize.Width - 2) / Math.Max(1, Math.Ceiling(SimpleEffects.Items.Count / 2.0)));
    }

    private void OnAdvanced(object sender, RoutedEventArgs e)
    {
        var (simple, advanced) = Advanced.IsOn ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
        SimpleSteps.Visibility = SimplePanel.Visibility = SurpriseButton.Visibility = simple;
        LayerRow.Visibility = LayerPanel.Visibility = StartFrom.Visibility = advanced;
        Rebuild();
    }

    /// <summary>Points the three steps at the look as it is now.</summary>
    private void ShowSimple()
    {
        if (_simpleColors is null || Advanced.IsOn) return;
        bool loading = _loadingControls;
        _loadingControls = true;
        var look = _edit.Current;
        int layers = look.Layers.Count;
        var main = Colorful.LastOrDefault() ?? look.Layers[^1];
        bool plain = layers == LayersFor(main.Effect, [RgbColor.White], null).Length;
        SimpleEffects.SelectedIndex = plain ? Math.Max(0, Array.FindIndex(Effects, e => e.Kind == main.Effect && e.Kind != EffectKind.Gradient)) : -1;
        SimpleHint.Text = plain ? "Follow the three steps below. Every change shows on the laptop right away."
            : $"This look mixes {layers} effects. Colors and lights change all of them; picking an effect starts simpler. Advanced lets you edit each one.";
        _simplePalettes.Select("", SimpleLookColors);
        _simpleColors.Set(SimpleLookColors);
        SimpleSpeed.Value = look.Speed;
        SimpleBrightness.Value = look.Brightness * 100;
        int[] lit = SimpleLights() ?? [.. _device.Lamps.Select(l => l.Index)];
        foreach (var (button, lamps) in Places()) button.IsChecked = lamps.SequenceEqual(lit);
        foreach (var lamp in _device.Lamps) _lightToggles[lamp.Index].IsChecked = lit.Contains(lamp.Index);
        _loadingControls = loading;
    }
}
