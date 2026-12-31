using AuraWave.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace AuraWave.App;

/// <summary>A row of colors to edit: click one to change or remove it, or add another.</summary>
internal sealed partial class ColorRow : StackPanel
{
    private readonly Style _iconButton;
    private RgbColor[] _colors = [];

    public ColorRow(Style iconButton)
    {
        _iconButton = iconButton;
        Orientation = Orientation.Horizontal;
        Spacing = 4;
    }

    public IReadOnlyList<RgbColor> Colors => _colors;

    /// <summary>The user changed a color.</summary>
    public event Action? Changed;

    public void Set(IReadOnlyList<RgbColor> colors)
    {
        if (colors.SequenceEqual(_colors)) return;
        _colors = [.. colors];
        Build();
    }

    private void Build()
    {
        Children.Clear();
        for (int i = 0; i < _colors.Length; i++) Children.Add(MakeButton(i));
        if (_colors.Length >= UserFile.MaxColors) return;
        var add = new Button { Style = _iconButton, Content = "\uE710", Width = 28 };
        AutomationProperties.SetName(add, "Add color");
        ToolTipService.SetToolTip(add, "Add a color to make a gradient");
        add.Click += (_, _) =>
        {
            _colors = [.. _colors, _colors.Length == 0 ? RgbColor.White : Turned(_colors[^1])];
            Build();
            Changed?.Invoke();
        };
        Children.Add(add);
    }

    private Button MakeButton(int i)
    {
        var fill = new SolidColorBrush(ToColor(_colors[i]));
        var button = new Button
        {
            Padding = new(0), Width = 30, Height = 32, CornerRadius = new(6), BorderThickness = new(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            Content = new Border { Background = fill, CornerRadius = new(5) },
        };
        AutomationProperties.SetName(button, $"Color {i + 1}, {_colors[i]}");
        var picker = new ColorPicker
        {
            Color = fill.Color, IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false, ColorSpectrumShape = ColorSpectrumShape.Ring,
        };
        picker.ColorChanged += (_, e) =>
        {
            fill.Color = e.NewColor;
            _colors = [.. _colors];
            _colors[i] = new(e.NewColor.R, e.NewColor.G, e.NewColor.B);
            AutomationProperties.SetName(button, $"Color {i + 1}, {_colors[i]}");
            Changed?.Invoke();
        };
        var remove = new Button { Content = "Remove this color", IsEnabled = _colors.Length > 1, HorizontalAlignment = HorizontalAlignment.Stretch };
        var flyout = new Flyout { Content = new StackPanel { Spacing = 8, Children = { picker, remove } } };
        remove.Click += (_, _) =>
        {
            flyout.Hide();
            _colors = [.. _colors.Where((_, n) => n != i)];
            Build();
            Changed?.Invoke();
        };
        button.Flyout = flyout;
        return button;
    }

    /// <summary>A new color that goes with the last one, so an added color is visible right away.</summary>
    private static RgbColor Turned(RgbColor c) => c.R == c.G && c.G == c.B ? new(0, 160, 255) : new(c.G, c.B, c.R);

    private static Color ToColor(RgbColor c) => Color.FromArgb(255, c.R, c.G, c.B);
}
