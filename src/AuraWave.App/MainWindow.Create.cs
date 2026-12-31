using AuraWave.Core;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace AuraWave.App;

// The Create screen: a stack of layers, each with its own lights, colors and effect.
public sealed partial class MainWindow
{
    private static readonly (EffectKind Kind, string Name, float Speed, float Scale, float Depth)[] Effects =
    [
        (EffectKind.Solid, "Static", 0.1f, 1, 0.5f),
        (EffectKind.Breathe, "Breathing", 0.16f, 1, 0.9f),
        (EffectKind.Wave, "Wave", 0.2f, 1, 0.9f),
        (EffectKind.Cycle, "Color cycle", 0.08f, 1, 0.5f),
        (EffectKind.Flow, "Flowing colors", 0.1f, 0.6f, 0.5f),
        (EffectKind.Comet, "Comet", 0.2f, 1, 0.5f),
        (EffectKind.Ripple, "Ripple", 0.24f, 1.4f, 0.9f),
        (EffectKind.Flicker, "Candle flicker", 0.8f, 1, 0.6f),
        (EffectKind.Noise, "Drifting colors", 0.12f, 1.2f, 0.5f),
        (EffectKind.Gradient, "Fixed colors", 0.1f, 0.6f, 0.5f),
    ];

    private readonly List<CanvasControl> _layerCards = [];
    private readonly List<ToggleButton> _lightToggles = [];
    private ColorRow _layerColors = null!;
    private EditHistory<Profile> _edit = new(Blank());
    private Profile? _savedLook; // what the last save or the starting point looked like
    private UserFile? _editing; // the saved preset being edited, if any
    private int _layer;

    private static Profile Blank() => new("", [new Layer(EffectKind.Solid) { Colors = [new(0, 160, 255)] }]) { Softness = 0 };

    private Layer Selected => _edit.Current.Layers[_layer];
    private bool HasUnsavedLook => !ReferenceEquals(_edit.Current, _savedLook) && _edit.Current != _savedLook;

    private void SetUpCreate()
    {
        _savedLook = _edit.Current;
        if (_library.LoadDraft() is { Preset: { } draft })
        {
            (_edit, LookName.Text) = (new(Editable(draft)), draft.Name == Unnamed ? "" : draft.Name);
            _savedLook = null;
        }

        _loadingControls = true;
        foreach (var effect in Effects) LayerEffect.Items.Add(effect.Name);
        _loadingControls = false;
        _layerColors = new ColorRow((Style)Root.Resources["IconButton"]);
        _layerColors.Changed += () => { ChangeLayer(l => l with { Colors = _layerColors.Colors }, "colors"); ShowLayer(); };
        LayerColors.Child = _layerColors;

        foreach (var lamp in _device.Lamps)
        {
            var toggle = new ToggleButton { Style = (Style)Root.Resources["LightToggle"] };
            string name = LightName(lamp);
            AutomationProperties.SetName(toggle, name);
            ToolTipService.SetToolTip(toggle, name);
            toggle.Click += (_, _) => PickLights(_device.Lamps.Where(l => _lightToggles[l.Index].IsChecked == true));
            _lightToggles.Add(toggle);
            LightPicker.Children.Add(toggle);
        }
        StageArea.SizeChanged += (_, _) => PlaceLights();
        StartFrom.Flyout = new MenuFlyout();
        ((MenuFlyout)StartFrom.Flyout).Opening += (_, _) => FillStartMenu();
        FillPaletteMenu();
    }

    private string LightName(LampInfo lamp)
    {
        if (lamp.Purposes.Contains("Control")) return $"Keyboard zone {lamp.Index + 1}";
        double x = lamp.Position.X * 1000, y = lamp.Position.Y * 1000;
        string where = (y < 130 ? "Back" : "Front") + (x < 180 ? " left" : " right");
        return where + (x is > 1 and < 359 ? (y < 130 ? ", back edge" : ", front edge") : y is > 1 and < 264 ? ", side" : ", corner");
    }

    private void PlaceLights()
    {
        var area = new Rect(0, 0, StageArea.ActualWidth, StageArea.ActualHeight);
        foreach (var lamp in _device.Lamps)
        {
            var (toggle, spot) = (_lightToggles[lamp.Index], LaptopRenderer.Spot(area, lamp));
            toggle.Visibility = spot.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
            if (spot.IsEmpty) continue;
            Canvas.SetLeft(toggle, spot.X);
            Canvas.SetTop(toggle, spot.Y);
            (toggle.Width, toggle.Height) = (spot.Width, spot.Height);
            toggle.CornerRadius = new(lamp.Purposes.Contains("Control") ? 8 : spot.Width / 2);
        }
    }

    /// <summary>The same look with every layer holding its own colors, so each can be edited alone.</summary>
    private static Profile Editable(Profile p)
    {
        var palette = Palette.Find(p.Palette, p.PaletteColors);
        return p with
        {
            Layers = p.Layers.Select(l => l.Colors is not null ? l
                : l.Effect is EffectKind.Solid or EffectKind.Wave or EffectKind.Breathe or EffectKind.Flicker or EffectKind.Ripple
                    ? l with { Colors = [palette.At(l.Offset)], Offset = 0 }
                    : l with { Colors = palette.Colors }).ToArray(),
        };
    }

    private void ShowCreate()
    {
        _playingMusic = false;
        PlaceLights();
        Rebuild();
    }

    // Opening and saving

    private async Task<bool> MayReplaceLook() => !HasUnsavedLook || await Ask(new ContentDialog
    {
        Title = "Replace your unsaved look?", Content = "The look on the Create screen hasn't been saved.", PrimaryButtonText = "Replace it",
    }) == ContentDialogResult.Primary;

    private void Open(Profile look, UserFile? file, string name)
    {
        _edit = new(Editable(look));
        (_savedLook, _editing, _layer, LookName.Text) = (_edit.Current, file, 0, name);
        if (Modes.SelectedItem == CreateMode) ShowCreate();
        else Modes.SelectedItem = CreateMode;
    }

    private async Task Edit(UserFile file)
    {
        if (await MayReplaceLook()) Open(file.Preset!, file, file.Name);
    }

    private async void OnCustomize(object sender, RoutedEventArgs e)
    {
        var (look, file) = (_player.Profile, _selected);
        if (await MayReplaceLook()) Open(look, file, file?.Name ?? _library.FreeName("My " + look.Name));
    }

    private async void OnNewLook(object sender, RoutedEventArgs e)
    {
        if (await MayReplaceLook()) Open(Blank(), null, "");
    }

    private void FillStartMenu()
    {
        var menu = (MenuFlyout)StartFrom.Flyout;
        menu.Items.Clear();
        Add("Blank", Blank());
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var preset in Presets.All) Add(preset.Name, preset);
        var mine = _library.Items.Where(i => i.Preset is not null).ToList();
        if (mine.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var file in mine) Add(file.Name, file.Preset!);

        // An ordinary step, so Undo brings the previous look back.
        void Add(string text, Profile look)
        {
            var entry = new MenuFlyoutItem { Text = text };
            entry.Click += (_, _) => { _layer = 0; _edit.Change(Editable(look)); Rebuild(); };
            menu.Items.Add(entry);
        }
    }

    private const string Unnamed = "Unnamed look";

    private void OnSaveLook(object sender, RoutedEventArgs e)
    {
        string name = UserFile.CleanText(LookName.Text, UserFile.MaxName);
        if (name == "") name = "My look";
        if (_editing is null || _library.Items.All(i => i.Id != _editing.Id)) name = _library.FreeName(name);
        var file = (_editing ?? new UserFile()) with { Preset = _edit.Current with { Name = name, Collection = "Mine", Description = "" } };
        if (!TrySave(file)) return;
        (_editing, _savedLook, LookName.Text) = (file, _edit.Current, name);
        KeepDraft();
        RefreshMine(file.Id);
        ShowToast($"Saved \u201C{name}\u201D to My presets.");
    }

    /// <summary>Unsaved work is still there after closing the app.</summary>
    private void KeepDraft()
    {
        string name = UserFile.CleanText(LookName.Text, UserFile.MaxName);
        try { _library.KeepDraft(HasUnsavedLook ? new UserFile { Preset = _edit.Current with { Name = name == "" ? Unnamed : name } } : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void OnUndo(object sender, RoutedEventArgs e) { if (_edit.Undo()) Rebuild(); }
    private void OnRedo(object sender, RoutedEventArgs e) { if (_edit.Redo()) Rebuild(); }

    // The layer stack

    private void ChangeLayers(Action<List<Layer>> change, int select)
    {
        var layers = _edit.Current.Layers.ToList();
        change(layers);
        _layer = select;
        _edit.Change(_edit.Current with { Layers = layers.ToArray() });
        Rebuild();
    }

    private void ChangeLayer(Func<Layer, Layer> change, string? key = null)
    {
        var layers = _edit.Current.Layers.ToArray();
        layers[_layer] = change(layers[_layer]);
        _edit.Change(_edit.Current with { Layers = layers }, key is null ? null : key + _layer);
        _player.Play(_edit.Current, crossfade: key is null);
        ShowHistory();
    }

    private void OnAddLayer(object sender, RoutedEventArgs e) =>
        ChangeLayers(l => l.Add(new Layer(EffectKind.Solid) { Colors = [new(255, 60, 140)], Lamps = [0, 1, 2, 3] }), _edit.Current.Layers.Count);

    private void ShowHistory()
    {
        (UndoButton.IsEnabled, RedoButton.IsEnabled) = (_edit.CanUndo, _edit.CanRedo);
        AddLayer.IsEnabled = _edit.Current.Layers.Count < Profile.MaxLayers;
    }

    /// <summary>Shows the current look from scratch: cards, controls and lights.</summary>
    private void Rebuild()
    {
        var layers = _edit.Current.Layers;
        _layer = Math.Clamp(_layer, 0, layers.Count - 1);
        _loadingControls = true;
        foreach (var canvas in _layerCards) canvas.RemoveFromVisualTree();
        _layerCards.Clear();
        LayerStrip.Items.Clear();
        for (int i = 0; i < layers.Count; i++) LayerStrip.Items.Add(MakeLayerCard(i));
        LayerStrip.SelectedIndex = _layer;
        LayerStrip.ScrollIntoView(LayerStrip.SelectedItem);
        _loadingControls = false;
        ShowLayer();
        ShowHistory();
        _player.Play(_edit.Current, crossfade: true);
    }

    private GridViewItem MakeLayerCard(int index)
    {
        var layer = _edit.Current.Layers[index];
        int count = _edit.Current.Layers.Count;
        var canvas = MakePresetCanvas(() => _edit.Current with
        {
            Layers = [_edit.Current.Layers[Math.Min(index, _edit.Current.Layers.Count - 1)] with { Hidden = false, Blend = BlendMode.Normal }],
        });
        canvas.Height = 66;
        canvas.Opacity = layer.Hidden ? 0.25 : 1;
        _layerCards.Add(canvas);
        string title = $"{index + 1}. {EffectName(layer.Effect)}";
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        Add("\uE76B", "Move down in the stack", index > 0, () => ChangeLayers(l => (l[index - 1], l[index]) = (l[index], l[index - 1]), index - 1));
        Add("\uE76C", "Move up in the stack", index < count - 1, () => ChangeLayers(l => (l[index + 1], l[index]) = (l[index], l[index + 1]), index + 1));
        Add(layer.Hidden ? "\uED1A" : "\uE7B3", layer.Hidden ? "Show" : "Hide", true, () => ChangeLayers(l => l[index] = l[index] with { Hidden = !layer.Hidden }, index));
        Add("\uE8C8", "Duplicate", count < Profile.MaxLayers, () => ChangeLayers(l => l.Insert(index + 1, l[index]), index + 1));
        Add("\uE74D", "Delete", count > 1, () => ChangeLayers(l => l.RemoveAt(index), Math.Max(index - 1, 0)));
        var item = new GridViewItem
        {
            Margin = new(0, 0, 8, 0),
            Content = new Border
            {
                Width = 184, Height = 136, CornerRadius = new(8), Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 20, 22, 30)),
                Child = new StackPanel
                {
                    Children = { canvas, new TextBlock { Text = title + (layer.Hidden ? " (hidden)" : ""), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(12, 6, 8, 4) }, buttons },
                },
            },
        };
        AutomationProperties.SetName(item, "Layer " + title);
        return item;

        void Add(string glyph, string name, bool enabled, Action run)
        {
            var button = new Button { Style = (Style)Root.Resources["IconButton"], Content = glyph, IsEnabled = enabled };
            AutomationProperties.SetName(button, $"{name}, layer {index + 1}");
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => run();
            buttons.Children.Add(button);
        }
    }

    private static string EffectName(EffectKind kind) => Effects.First(e => e.Kind == kind).Name;

    // The controls of the selected layer

    private void OnLayerSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || LayerStrip.SelectedIndex < 0) return;
        _layer = LayerStrip.SelectedIndex;
        ShowLayer();
    }

    private void ShowLayer()
    {
        _loadingControls = true;
        var l = Selected;
        LayerTitle.Text = $"Layer {_layer + 1}";
        LayerEffect.SelectedIndex = Array.FindIndex(Effects, e => e.Kind == l.Effect);
        bool canDim = CanDim(l.Effect);
        LayerMix.Items.Clear();
        LayerMix.Items.Add("Cover");
        LayerMix.Items.Add("Add light");
        if (canDim || l.Blend == BlendMode.Multiply) LayerMix.Items.Add("Dim");
        LayerMix.SelectedIndex = (int)l.Blend;
        foreach (var lamp in _device.Lamps) _lightToggles[lamp.Index].IsChecked = l.Covers(lamp.Index, lamp.Purposes.Contains("Control"));
        _layerColors.Set(l.Colors!);
        ShowColorsTitle();

        bool dims = l.Blend == BlendMode.Multiply;
        LayerSpeed.Value = Math.Abs(l.Speed);
        LayerAngle.Value = ((l.Angle % 360) + 360) % 360;
        LayerSize.Value = l.Scale;
        LayerBrightness.Header = dims ? "Strength" : "Brightness";
        LayerBrightness.Value = (dims ? l.Opacity : l.Brightness) * 100;
        LayerSoftness.Value = l.Softness * 100;
        ShowDirection();
        LayerSpeed.Visibility = If(l.Effect is not (EffectKind.Solid or EffectKind.Gradient));
        LayerAngle.Visibility = If(l.Effect is EffectKind.Wave or EffectKind.Flow or EffectKind.Comet or EffectKind.Gradient || !dims && l.Colors!.Count > 1 && canDim || l.Effect == EffectKind.Solid && l.Colors!.Count > 1);
        LayerSize.Visibility = If(l.Effect is not (EffectKind.Solid or EffectKind.Breathe or EffectKind.Cycle));
        _loadingControls = false;

        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Only effects that get darker and brighter can dim the layers below.</summary>
    private static bool CanDim(EffectKind e) => e is EffectKind.Wave or EffectKind.Breathe or EffectKind.Flicker or EffectKind.Ripple or EffectKind.Comet;

    private void ShowColorsTitle() => ColorsTitle.Text = _layerColors.Colors.Count > 1 ? "Colors (a gradient)" : "Color";
    private void ShowDirection() => LayerAngle.Header = "Direction  " + "\u2192\u2198\u2193\u2199\u2190\u2196\u2191\u2197"[(int)Math.Round(LayerAngle.Value / 45) % 8];

    private void OnLayerEffect(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || LayerEffect.SelectedIndex < 0) return;
        var effect = Effects[LayerEffect.SelectedIndex];
        ChangeLayers(l => l[_layer] = l[_layer] with
        {
            Effect = effect.Kind, Speed = effect.Speed, Scale = effect.Scale, Depth = effect.Depth, Offset = 0, Opacity = 1,
            Blend = l[_layer].Blend == BlendMode.Multiply && !CanDim(effect.Kind) ? BlendMode.Normal : l[_layer].Blend,
        }, _layer);
    }

    private void OnLayerMix(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || LayerMix.SelectedIndex < 0) return;
        var blend = (BlendMode)LayerMix.SelectedIndex;
        ChangeLayers(l => l[_layer] = l[_layer] with { Blend = blend }, _layer);
    }

    private void OnLayerTuned(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loadingControls || _layerColors is null) return;
        ShowDirection();
        var slider = (Slider)sender;
        float value = (float)slider.Value;
        ChangeLayer(l => slider == LayerSpeed ? l with { Speed = value }
            : slider == LayerAngle ? l with { Angle = value }
            : slider == LayerSize ? l with { Scale = value }
            : slider == LayerSoftness ? l with { Softness = value / 100 }
            : l.Blend == BlendMode.Multiply ? l with { Opacity = value / 100 } : l with { Brightness = value / 100 }, slider.Name);
    }

    private void OnPickAll(object sender, RoutedEventArgs e) => PickLights(_device.Lamps);
    private void OnPickNone(object sender, RoutedEventArgs e) => PickLights([]);
    private void OnPickKeyboard(object sender, RoutedEventArgs e) => PickLights(_device.Lamps.Where(l => l.Purposes.Contains("Control")));
    private void OnPickEdge(object sender, RoutedEventArgs e) => PickLights(_device.Lamps.Where(l => !l.Purposes.Contains("Control")));

    private void PickLights(IEnumerable<LampInfo> lamps)
    {
        int[] picked = lamps.Select(l => l.Index).ToArray();
        foreach (var toggle in _lightToggles) toggle.IsChecked = picked.Contains(_lightToggles.IndexOf(toggle));
        ChangeLayer(l => l with { Region = LampRegion.All, Lamps = picked.Length == _device.Lamps.Count ? null : picked });
    }

    private void FillPaletteMenu()
    {
        var menu = new MenuFlyout();
        foreach (var palette in Palette.BuiltIn) Add(palette.Name, () => UseColors(palette.Colors));
        menu.Items.Add(new MenuFlyoutSeparator());
        var mine = _library.Items.Where(i => i.Palette is not null).ToList();
        foreach (var file in mine) Add(file.Name, () => UseColors(file.Palette!.Colors));
        if (mine.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        Add("Save these colors as a palette", () => _ = EditPalette(new UserFile { Palette = new(_library.FreeName("My palette"), _layerColors.Colors) }));
        FromPalette.Flyout = menu;

        void Add(string text, Action run)
        {
            var entry = new MenuFlyoutItem { Text = text };
            entry.Click += (_, _) => run();
            menu.Items.Add(entry);
        }
        void UseColors(IReadOnlyList<RgbColor> colors)
        {
            ChangeLayer(l => l with { Colors = colors });
            ShowLayer();
        }
    }
}
