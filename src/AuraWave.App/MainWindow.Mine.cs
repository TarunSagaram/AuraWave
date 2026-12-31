using AuraWave.Core;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Windows.Storage.Pickers;

namespace AuraWave.App;

// What the user has made: saved presets, Music Vibe setups and palettes.
public sealed partial class MainWindow
{
    private readonly List<CanvasControl> _mineCards = [];
    private UserFile? _selected; // the saved item being shown and tuned
    private DispatcherQueueTimer? _toastTimer;

    /// <summary>Rebuilds the cards. Selecting one here doesn't restart it.</summary>
    private void RefreshMine(Guid? select = null)
    {
        select ??= _selected?.Id;
        _loadingControls = true;
        foreach (var canvas in _mineCards) canvas.RemoveFromVisualTree();
        _mineCards.Clear();
        Mine.Items.Clear();
        foreach (var file in _library.Items.Where(i => i.Palette is null).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var card = MakeMineCard(file);
            Mine.Items.Add(card);
            if (file.Id == select) Mine.SelectedItem = card;
        }
        MineEmpty.Visibility = Mine.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Modes.SelectedItem == MineMode) _selected = (Mine.SelectedItem as GridViewItem)?.Tag as UserFile;
        _loadingControls = false;
    }

    private GridViewItem MakeMineCard(UserFile file)
    {
        var canvas = file.Music is { } music ? MakeMusicCanvas(() => music.Settings) : MakePresetCanvas(() => file.Preset!);
        _mineCards.Add(canvas);
        var item = MakeCardItem(canvas, file.Name, file.Music is null ? file.Name : file.Name + " (Music Vibe)");
        item.Tag = file;
        var menu = new MenuFlyout();
        if (file.Preset is not null) Add("Edit", () => _ = Edit(file));
        Add("Rename", () => _ = Rename(file));
        Add("Duplicate", () =>
        {
            var copy = (file with { Id = Guid.NewGuid() }).Renamed(_library.FreeName(file.Name));
            if (TrySave(copy)) RefreshMine();
        });
        Add("Export", () => _ = Export(file));
        Add("Delete", () => Delete(file));
        var more = new Button
        {
            Style = (Style)Root.Resources["IconButton"], Content = "\uE712", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new(0, 0, 4, 2), Flyout = menu,
        };
        AutomationProperties.SetName(more, "More for " + file.Name);
        var content = (Grid)((Border)item.Content).Child;
        content.Children.Add(more);
        if (file.Music is not null)
            content.Children.Add(new FontIcon { Glyph = "\uE8D6", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 10, 12, 0) });
        item.ContextFlyout = menu;
        return item;

        void Add(string text, Action run)
        {
            var entry = new MenuFlyoutItem { Text = text };
            entry.Click += (_, _) => run();
            menu.Items.Add(entry);
        }
    }

    private void OnMineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || (Mine.SelectedItem as GridViewItem)?.Tag is not UserFile file) return;
        _selected = file;
        ShowMine(file);
    }

    private void ShowMine(UserFile file)
    {
        if (file.Music is { } music) ShowMusic(music.Settings);
        else Show(file.Preset!);
    }

    /// <summary>The save button next to the name: updates a saved item, or keeps a tuned preset or music style as a new one.</summary>
    private async void OnSaveTuned(object sender, RoutedEventArgs e)
    {
        if (_selected is { } old)
        {
            var updated = old.Music is { } m ? old with { Music = m with { Settings = _player.MusicSettings } } : old with { Preset = _player.Profile };
            if (!TrySave(updated)) return;
            RefreshMine(updated.Id);
            ShowToast($"Saved your changes to \u201C{updated.Name}\u201D.", undo: () => { if (TrySave(old)) { RefreshMine(old.Id); if (_selected?.Id == old.Id) ShowMine(old); } });
            return;
        }
        string suggestion = _library.FreeName(_playingMusic ? "My " + PresetName.Text : "My " + _player.Profile.Name);
        if (await AskName("Save to My presets", suggestion) is not { } name) return;
        var file = _playingMusic
            ? new UserFile { Music = new(name, _player.MusicSettings) }
            : new UserFile { Preset = _player.Profile with { Name = name, Collection = "Mine", Description = "" } };
        if (!TrySave(file)) return;
        RefreshMine(file.Id);
        Modes.SelectedItem = MineMode;
    }

    private async Task<string?> AskName(string title, string start)
    {
        var box = new TextBox { Text = start, MaxLength = UserFile.MaxName, MinWidth = 320 };
        AutomationProperties.SetName(box, "Name");
        box.Loaded += (_, _) => box.SelectAll();
        var dialog = new ContentDialog { Title = title, Content = box, PrimaryButtonText = "Save" };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = UserFile.CleanText(box.Text, UserFile.MaxName) != "";
        return await Ask(dialog) == ContentDialogResult.Primary ? UserFile.CleanText(box.Text, UserFile.MaxName) : null;
    }

    private async Task Rename(UserFile file)
    {
        if (await AskName("Rename", file.Name) is not { } name || !TrySave(file.Renamed(name))) return;
        if (_editing?.Id == file.Id) LookName.Text = name;
        RefreshMine();
        if (_selected?.Id == file.Id) PresetName.Text = name;
    }

    private void Delete(UserFile file)
    {
        if (!Try(() => _library.Delete(file.Id), "It couldn't be deleted.")) return;
        if (_editing?.Id == file.Id) _editing = null;
        Refresh();
        ShowToast($"Deleted \u201C{file.Name}\u201D.", undo: () => { if (TrySave(file)) Refresh(); });

        void Refresh() { if (file.Palette is null) RefreshMine(); else RefreshPalettes(); }
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(AppWindow.Id) { FileTypeFilter = { UserFile.Extension } };
        if (await picker.PickSingleFileAsync() is { } picked) Import(picked.Path);
    }

    private void Import(string path)
    {
        try
        {
            var file = _library.Import(path);
            string free = _library.Items.Count(i => string.Equals(i.Name, file.Name, StringComparison.OrdinalIgnoreCase)) > 1 ? _library.FreeName(file.Name) : file.Name;
            if (free != file.Name) _library.Save(file = file.Renamed(free));
            if (file.Palette is not null) { RefreshPalettes(); ShowToast($"Added the palette \u201C{file.Name}\u201D."); return; }
            RefreshMine(file.Id);
            if (_selected is not null) ShowMine(_selected);
            ShowToast($"Added \u201C{file.Name}\u201D.");
        }
        catch (FormatException error) { ShowToast(error.Message, InfoBarSeverity.Error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ShowToast("That file couldn't be opened.", InfoBarSeverity.Error); }
    }

    private async Task Export(UserFile file)
    {
        string name = string.Concat(file.Name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = name == "" ? "Preset" : name, DefaultFileExtension = UserFile.Extension };
        picker.FileTypeChoices.Add("AuraWave file", [UserFile.Extension]);
        if (await picker.PickSaveFileAsync() is not { } target) return;
        if (Try(() => UserLibrary.Export(file, target.Path), "The file couldn't be written.")) ShowToast($"Exported \u201C{file.Name}\u201D.");
    }

    // Palettes

    private PalettePicker _palettes = null!;       // next to the sliders
    private PalettePicker _simplePalettes = null!; // Create, simple
    private PalettePicker _layerPalettes = null!;  // Create, one layer

    private void SetUpPalettes()
    {
        _palettes = new(null, _accent) { Width = 390, Height = 400 };
        _simplePalettes = new("2  Pick colors", _accent);
        _layerPalettes = new(null, _accent) { Width = 390, Height = 400 };
        PaletteButton.Flyout = new Flyout { Content = _palettes, Placement = FlyoutPlacementMode.Left };
        FromPalette.Flyout = new Flyout { Content = _layerPalettes, Placement = FlyoutPlacementMode.Left };
        SimplePalettes.Child = _simplePalettes;
        _palettes.Picked += UsePalette;
        _simplePalettes.Picked += (_, _, palette) => UseSimpleColors(palette.Colors);
        _layerPalettes.Picked += (_, _, palette) => { ChangeLayer(l => l with { Colors = palette.Colors }); ShowLayer(); };
        RefreshPalettes();
    }

    private void RefreshPalettes()
    {
        var mine = _library.Items.Where(i => i.Palette is not null).ToList();
        foreach (var picker in new[] { _palettes, _simplePalettes, _layerPalettes }) picker.Fill(mine, Menu);

        MenuFlyout Menu(UserFile file)
        {
            var menu = new MenuFlyout();
            Add("Edit", () => _ = EditPalette(file));
            Add("Export", () => _ = Export(file));
            Add("Delete", () => Delete(file));
            return menu;

            void Add(string text, Action run)
            {
                var entry = new MenuFlyoutItem { Text = text };
                entry.Click += (_, _) => run();
                menu.Items.Add(entry);
            }
        }
    }

    private void SelectPalette(string name, IReadOnlyList<RgbColor>? colors, bool music)
    {
        _palettes.Music = music;
        _palettes.Select(name, colors);
        ShowPalette(name, Palette.Find(name, colors));
    }

    private void ShowPalette(string name, Palette palette)
    {
        PaletteName.Text = name;
        PaletteSwatch.Background = PalettePicker.Brush(palette);
    }

    private async void OnNewPalette(object sender, RoutedEventArgs e) =>
        await EditPalette(new UserFile { Palette = new(_library.FreeName("My palette"), [new(0, 229, 160), new(106, 76, 255), new(255, 46, 147)]) });

    private async Task EditPalette(UserFile file)
    {
        var name = new TextBox { Header = "Name", Text = file.Name, MaxLength = UserFile.MaxName, MinWidth = 320 };
        var row = new ColorRow((Style)Root.Resources["IconButton"]);
        row.Set(file.Palette!.Colors);
        var dialog = new ContentDialog
        {
            Title = "Your palette", PrimaryButtonText = "Save",
            Content = new StackPanel { Spacing = 12, Children = { name, new TextBlock { Text = "Click a color to change it", Style = (Style)Root.Resources["Quiet"] }, row } },
        };
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = UserFile.CleanText(name.Text, UserFile.MaxName) != "";
        if (await Ask(dialog) != ContentDialogResult.Primary) return;
        var saved = file with { Palette = new(UserFile.CleanText(name.Text, UserFile.MaxName), row.Colors) };
        if (!TrySave(saved)) return;
        RefreshPalettes();
        if (Modes.SelectedItem == CreateMode) return;
        _palettes.Select(saved.Name, saved.Palette!.Colors);
        UsePalette(saved.Name, saved.Palette.Colors, Palette.Find(null, saved.Palette.Colors));
    }

    // Messages

    private bool TrySave(UserFile file) => Try(() => _library.Save(file), "It couldn't be saved.");

    private bool Try(Action action, string problem)
    {
        try { action(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowToast(problem + " " + e.Message, InfoBarSeverity.Error);
            return false;
        }
    }

    private void ShowToast(string text, InfoBarSeverity severity = InfoBarSeverity.Success, Action? undo = null)
    {
        Toast.Message = text;
        Toast.Severity = severity;
        Toast.ActionButton = null;
        if (undo is not null)
        {
            var button = new Button { Content = "Undo" };
            button.Click += (_, _) => { Toast.IsOpen = false; undo(); };
            Toast.ActionButton = button;
        }
        Toast.IsOpen = true;
        if (_toastTimer is null)
        {
            _toastTimer = DispatcherQueue.CreateTimer();
            _toastTimer.IsRepeating = false;
            _toastTimer.Tick += (_, _) => Toast.IsOpen = false;
        }
        _toastTimer.Interval = TimeSpan.FromSeconds(undo is null ? 6 : 12);
        _toastTimer.Start();
    }
}
