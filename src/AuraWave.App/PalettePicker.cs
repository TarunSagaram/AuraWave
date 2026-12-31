using AuraWave.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace AuraWave.App;

/// <summary>All palettes as named swatches, with a search box and a group filter.</summary>
internal sealed partial class PalettePicker : Grid
{
    private const string All = "All colors", Mine = "Mine";
    private static readonly (string Name, float From, float To)[] ColorWords =
        [("red", 345, 375), ("orange", 15, 45), ("yellow", 45, 68), ("green", 68, 160), ("teal", 160, 195), ("blue", 195, 255), ("purple", 255, 292), ("pink", 292, 345)];

    private readonly TextBox _search = new() { PlaceholderText = "Search" };
    private readonly ComboBox _group = new() { Width = 122 };
    private readonly GridView _swatches = new() { SelectionMode = ListViewSelectionMode.Single, Padding = new(0) };
    private readonly TextBlock _nothing = new() { Text = "No match. Try a color like \u201Cblue\u201D.", FontSize = 13, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly List<(GridViewItem Item, Palette Palette, string Name, string Group, string Words)> _all = [];
    private bool _loading, _music;
    private (string Name, IReadOnlyList<RgbColor>? Colors) _wanted = ("", null);

    /// <param name="title">Shown in front of the search box, or null for none.</param>
    /// <param name="accent">The app's own accent. A flyout doesn't get it from the window.</param>
    public PalettePicker(string? title, Brush accent)
    {
        foreach (string key in new[] { "GridViewItemSelectedBorderBrush", "GridViewItemSelectedPointerOverBorderBrush", "GridViewItemSelectedPressedBorderBrush" }) Resources[key] = accent;
        _swatches.SizeChanged += (_, e) =>
        {
            // As many as fit, sharing the width evenly. Room is left for the scroll bar.
            double room = e.NewSize.Width - 16;
            if (_swatches.ItemsPanelRoot is ItemsWrapGrid grid && room > 0) grid.ItemWidth = Math.Floor(room / Math.Max(1, Math.Floor(room / 90)));
        };
        RowSpacing = 6;
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new());
        var bar = new Grid { ColumnSpacing = 6 };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) bar.ColumnDefinitions.Add(new() { Width = width });
        if (title is not null) bar.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 6, 0) });
        AutomationProperties.SetName(_search, "Search palettes");
        ToolTipService.SetToolTip(_search, "A name, a group or a color, like \u201Cblue\u201D");
        AutomationProperties.SetName(_group, "Palette group");
        AutomationProperties.SetName(_swatches, "Palettes");
        SetColumn(_search, 1);
        SetColumn(_group, 2);
        SetRow(_swatches, 1);
        SetRow(_nothing, 1);
        bar.Children.Add(_search);
        bar.Children.Add(_group);
        Children.Add(bar);
        Children.Add(_swatches);
        Children.Add(_nothing);
        foreach (string g in new[] { All }.Concat(Palette.Groups).Append(Mine)) _group.Items.Add(g);
        _group.SelectedIndex = 0;
        _group.SelectionChanged += (_, _) => Filter();
        _search.TextChanged += (_, _) => Filter();
        _swatches.SelectionChanged += (_, _) =>
        {
            if (_loading || _swatches.SelectedItem is not GridViewItem item) return;
            var (_, palette, name, _, _) = _all.First(a => a.Item == item);
            _wanted = (name, palette.Name == "" ? palette.Colors : null);
            Picked?.Invoke(name, _wanted.Colors, palette);
        };
    }

    /// <summary>The user chose a palette. The colors are given only for one the user made.</summary>
    public event Action<string, IReadOnlyList<RgbColor>?, Palette>? Picked;

    /// <summary>Whether to offer the choices that only make sense with music.</summary>
    public bool Music
    {
        get => _music;
        set { if (_music != value) { _music = value; Filter(); } }
    }

    public void Fill(IEnumerable<UserFile> mine, Func<UserFile, MenuFlyout> menu)
    {
        _all.Clear();
        foreach (var p in Palette.ForMusic) Add(p, p.Name, "Music", null);
        foreach (var file in mine) Add(Palette.Find(null, file.Palette!.Colors), file.Name, Mine, menu(file));
        foreach (var p in Palette.BuiltIn) Add(p, p.Name, p.Group, null);
        Filter();

        void Add(Palette palette, string name, string group, MenuFlyout? flyout)
        {
            var item = new GridViewItem
            {
                Margin = new(0, 0, 4, 4), Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, ContextFlyout = flyout,
                Content = new StackPanel
                {
                    Padding = new(3), Spacing = 2,
                    Children =
                    {
                        new Border { Height = 28, CornerRadius = new(5), Background = Brush(palette) },
                        new TextBlock { Text = name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
            };
            AutomationProperties.SetName(item, name + " palette");
            ToolTipService.SetToolTip(item, name == Palette.AutoMix ? "Moves through matching palettes during a song" : name == Palette.AlbumArt ? "The colors of the song's cover, if your music player shares it. Read on this PC only." : flyout is null ? name : name + " (right-click to edit)");
            string words = string.Join(' ', palette.Colors.Select(Word).Distinct());
            _all.Add((item, palette, name, group, $"{name} {group} {words}"));
        }
    }

    public void Select(string name, IReadOnlyList<RgbColor>? colors)
    {
        _wanted = (name, colors);
        ShowSelection();
    }

    private void Filter()
    {
        string group = (string)_group.SelectedItem;
        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _loading = true;
        _swatches.Items.Clear();
        foreach (var a in _all)
            if ((_music || a.Group != "Music") && (group == All || a.Group == group) && words.All(w => a.Words.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                _swatches.Items.Add(a.Item);
        _nothing.Text = group == Mine && words.Length == 0 ? "You haven't made a palette yet." : "No match. Try a color like \u201Cblue\u201D.";
        _nothing.Visibility = _swatches.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        ShowSelection();
    }

    private void ShowSelection()
    {
        _loading = true;
        _swatches.SelectedItem = _all.Where(a => _wanted.Colors is null ? a.Palette.Name != "" && a.Name == _wanted.Name : a.Palette.Colors.SequenceEqual(_wanted.Colors))
            .Select(a => a.Item).FirstOrDefault(_swatches.Items.Contains);
        if (_swatches.SelectedItem is { } item) _swatches.ScrollIntoView(item);
        _loading = false;
    }

    public static Brush Brush(Palette palette)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
        for (int i = 0; i <= 12; i++)
        {
            var c = palette.At(i / 12f * (palette.Colors.Count - 1f) / palette.Colors.Count);
            brush.GradientStops.Add(new() { Offset = i / 12.0, Color = Color.FromArgb(255, c.R, c.G, c.B) });
        }
        return brush;
    }

    private static string Word(RgbColor c)
    {
        float r = c.R, g = c.G, b = c.B, top = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b));
        if (top - low < 0.2f * top) return "white";
        float hue = top == r ? 60 * ((g - b) / (top - low)) : top == g ? 120 + 60 * ((b - r) / (top - low)) : 240 + 60 * ((r - g) / (top - low));
        hue = (hue + 360) % 360;
        if (hue < 15) hue += 360;
        return ColorWords.First(w => hue >= w.From && hue < w.To || w.Name == "pink").Name;
    }
}
