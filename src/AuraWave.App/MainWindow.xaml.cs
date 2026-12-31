using System.Numerics;
using System.Runtime.InteropServices;
using AuraWave.Core;
using AuraWave.Windows;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Color = Windows.UI.Color;

namespace AuraWave.App;

public sealed partial class MainWindow : Window
{
    private const int CardsPerRow = 6;
    private static readonly (MusicStyle Style, string Name, string Description)[] MusicStyles =
    [
        (MusicStyle.Spectrum, "Spectrum", "Notes across the keys, bass around the edge"),
        (MusicStyle.BassPulse, "Bass Pulse", "Every beat spreads out from the middle"),
        (MusicStyle.Flow, "Flow", "Colors that speed up as the music builds"),
        (MusicStyle.Stereo, "Stereo", "Left and right speakers light their own side"),
    ];

    private readonly SimulatedLampDevice _device = new(keepHistory: false);
    private readonly EffectPlayer _player;
    private readonly RealLights _lights;
    private readonly DispatcherQueueTimer _timer;
    private readonly TrayIcon _tray;
    private readonly EffectEngine _previewEngine;
    private readonly List<(CanvasControl Canvas, Profile Preset)> _cards = [];
    private readonly List<CanvasControl> _styleCards = [];
    private readonly LaptopRenderer _laptop = new();
    private readonly SpectrumRenderer _spectrum = new();
    private readonly SoundCapture _sound = new();
    private readonly MusicVisualizer _music;
    private readonly SolidColorBrush _accent;
    private readonly bool _animate = new UISettings().AnimationsEnabled; // Windows' reduced-motion setting
    private readonly long _start = TimeProvider.System.GetTimestamp();
    private Vector3 _accentNow = new(0, 229, 160);
    private int _frame;
    private bool _loadingControls, _quitting, _asking;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleArea);
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.Dark;
        _accent = (SolidColorBrush)Root.Resources["AccentGlow"];
        _previewEngine = new EffectEngine(_device.Lamps);
        _player = new EffectPlayer(_device, Presets.All[0]);

        foreach (var palette in Palette.BuiltIn) Palettes.Items.Add(MakeSwatch(palette));
        foreach (var preset in Presets.All) Gallery.Items.Add(MakeCard(preset));
        Gallery.SelectedIndex = 0;
        _music = new MusicVisualizer(_device.Lamps, () => _sound.Latest);
        foreach (var (style, name, description) in MusicStyles) Styles.Items.Add(MakeStyleCard(style, name, description));
        Styles.SelectedIndex = 0;

        Root.Loaded += (_, _) =>
        {
            double scale = Root.XamlRoot.RasterizationScale;
            var screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            AppWindow.Resize(new((int)Math.Min(1280 * scale, screen.Width * 0.95), (int)Math.Min(880 * scale, screen.Height * 0.95)));
            if (AppWindow.Presenter is OverlappedPresenter p) (p.PreferredMinimumWidth, p.PreferredMinimumHeight) = ((int)(980 * scale), (int)(700 * scale));
        };
        _lights = new RealLights(App.Fake);
        nint window = WinRT.Interop.WindowNative.GetWindowHandle(this);
        string icon = Path.Combine(AppContext.BaseDirectory, "AuraWave.ico");
        AppWindow.SetIcon(icon);
        _tray = new TrayIcon(window, icon, () => ControlLights.IsOn, () => MusicOn);
        _tray.ToggleMusic += () => Modes.SelectedItem = MusicOn ? PresetsMode : MusicMode;
        _tray.ShowWindow += BringToFront;
        _tray.LightsOff += () => ControlLights.IsOn = false;
        _tray.Quit += Quit;
        AppWindow.Closing += OnClosing;
        ShowStatus();

        // A timer, not the draw event: the lights must keep going while the window is minimized.
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(15);
        _timer.Tick += (_, _) =>
        {
            // Asked each time: the Activated event is wrong when the app starts behind another window.
            _lights.WindowInFront = GetForegroundWindow() == window;
            bool visible = AppWindow.IsVisible && AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            // Listen only while there is something to show it on.
            if (MusicOn && (visible || ControlLights.IsOn)) _sound.Start();
            else _sound.Stop();
            if (visible || ControlLights.IsOn)
            {
                _player.Tick();
                _lights.Tick(_player.Requested);
            }
            if (visible) Redraw();
            ShowStatus();
        };
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _sound.Dispose();
            _tray.Dispose();
            _lights.TurnOff();
            _player.Dispose();
            _device.Dispose();
        };
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    private double Seconds => TimeProvider.System.GetElapsedTime(_start).TotalSeconds;

    /// <summary>The laptop view follows the lights at about 30 frames a second. Previews are slower, and rest while another window is in front.</summary>
    private void Redraw()
    {
        _frame++;
        if (_frame % 2 != 0) return;
        Stage.Invalidate();
        UpdateAccent();
        if (MusicOn)
        {
            Spectrum.Invalidate();
            ShowSound();
            if (_animate && _lights.WindowInFront) _styleCards[_frame / 2 % _styleCards.Count].Invalidate();
            return;
        }
        if (_animate && _lights.WindowInFront) _cards[_frame / 2 % _cards.Count].Canvas.Invalidate();
        if (_animate && _lights.WindowInFront) _cards[(_frame / 2 + _cards.Count / 2) % _cards.Count].Canvas.Invalidate();
    }

    public void BringToFront()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void Quit()
    {
        _quitting = true;
        Close();
    }

    /// <summary>Closing only needs a question while the lights are in use. Otherwise there is nothing to keep running.</summary>
    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_quitting || !ControlLights.IsOn) return;
        args.Cancel = true;
        if (_asking) return;
        _asking = true;
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
            Title = "Keep your lighting running?",
            Content = "AuraWave can keep running next to the clock. Quitting gives your lights back to Windows and Armoury Crate.",
            PrimaryButtonText = "Keep running",
            SecondaryButtonText = "Quit",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        // Windows' own accent can be too dark for the button's black text; the app's accent is always light.
        foreach (string key in new[] { "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed" })
            dialog.Resources[key] = _accent;
        foreach (string key in new[] { "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" })
            dialog.Resources[key] = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        var answer = await dialog.ShowAsync();
        _asking = false;
        if (answer == ContentDialogResult.Primary) AppWindow.Hide();
        else if (answer == ContentDialogResult.Secondary) Quit();
    }

    private async void OnOpenSettings(object sender, RoutedEventArgs e) =>
        await global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:personalization-lighting"));

    private async void OnControlLightsToggled(object sender, RoutedEventArgs e)
    {
        if (ControlLights.IsOn) await _lights.TurnOnAsync();
        else _lights.TurnOff();
        ShowStatus();
    }

    private void ShowStatus()
    {
        var (text, color) = _lights.State switch
        {
            LightState.Off => ("Simulation: your real lights don't change", Color.FromArgb(255, 160, 166, 180)),
            LightState.Connecting => ("Connecting to your lights", Color.FromArgb(255, 255, 200, 90)),
            LightState.InControl => ("Controlling your lights", Color.FromArgb(255, 80, 230, 140)),
            LightState.TakenInBackground => ("Another app has the lights. Click this window to take them back.", Color.FromArgb(255, 255, 160, 60)),
            LightState.Refused => ("Windows isn't giving AuraWave the lights. Check Settings > Personalization > Dynamic Lighting.", Color.FromArgb(255, 255, 160, 60)),
            LightState.NotFound => ("Your laptop's lights weren't found. Turn the switch off and on to try again.", Color.FromArgb(255, 255, 110, 100)),
            _ => ("The lights stopped responding. Turn the switch off and on to try again.", Color.FromArgb(255, 255, 110, 100)),
        };
        ShowBackground();
        if (StatusText.Text == text) return;
        _tray.SetTip("AuraWave: " + text);
        StatusText.Text = text;
        StatusDot.Fill = new SolidColorBrush(color);
    }

    private void ShowBackground()
    {
        bool on = ControlLights.IsOn;
        string text = !RealLights.HasPackage && App.Fake == FakeLights.None ? "In the background: no. Open AuraWave from the Start menu to allow it."
            : _lights.Background switch
            {
                BackgroundAccess.Keeps => "In the background: yes, AuraWave keeps your lights.",
                BackgroundAccess.Loses => "In the background: no. Drag AuraWave to the top of Background light control.",
                _ => "In the background: not checked yet. Click another app for a few seconds.",
            };
        var wanted = on ? Visibility.Visible : Visibility.Collapsed;
        if (BackgroundPanel.Visibility != wanted) BackgroundPanel.Visibility = wanted;
        if (BackgroundText.Text == text) return;
        BackgroundText.Text = text;
        OpenSettings.Visibility = _lights.Background == BackgroundAccess.Keeps ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnDrawStage(CanvasControl sender, CanvasDrawEventArgs args) =>
        _laptop.Draw(sender, args.DrawingSession,
            StageArea.TransformToVisual(Stage).TransformBounds(new Rect(0, 0, StageArea.ActualWidth, StageArea.ActualHeight)), _device.Current);

    /// <summary>Buttons and highlights lean toward the lights' own color, kept light enough to read.</summary>
    private void UpdateAccent()
    {
        var sum = Vector3.Zero;
        foreach (var c in _device.Current) sum += new Vector3(c.R, c.G, c.B);
        float peak = Math.Max(sum.X, Math.Max(sum.Y, sum.Z));
        if (peak < 1) return;
        var target = Vector3.Lerp(sum / peak * 255, new Vector3(255), 0.3f);
        _accentNow = Vector3.Lerp(_accentNow, target, 0.05f);
        _accent.Color = Color.FromArgb(255, (byte)_accentNow.X, (byte)_accentNow.Y, (byte)_accentNow.Z);
    }

    private GridViewItem MakeCard(Profile preset)
    {
        var canvas = new CanvasControl { ClearColor = Color.FromArgb(255, 12, 13, 18) };
        var colors = new RgbColor[_previewEngine.LampCount];
        canvas.Draw += (s, e) =>
        {
            _previewEngine.Render(preset, (_animate ? Seconds : 4) * preset.Speed, colors);
            LaptopRenderer.DrawCard(s, e.DrawingSession, s.Size.ToVector2(), colors);
        };
        _cards.Add((canvas, preset));
        return MakeCardItem(canvas, preset.Name, preset.Description);
    }

    private GridViewItem MakeStyleCard(MusicStyle style, string name, string description)
    {
        var canvas = new CanvasControl { ClearColor = Color.FromArgb(255, 12, 13, 18) };
        var colors = new RgbColor[_device.Lamps.Count];
        var preview = new MusicVisualizer(_device.Lamps, () => _sound.Latest is { IsSilent: false } live ? live : DemoSound());
        double last = Seconds;
        canvas.Draw += (s, e) =>
        {
            preview.Settings = _music.Settings with { Style = style, Brightness = 1 };
            preview.Render(Seconds - last, colors);
            last = Seconds;
            LaptopRenderer.DrawCard(s, e.DrawingSession, s.Size.ToVector2(), colors);
        };
        _styleCards.Add(canvas);
        return MakeCardItem(canvas, name, description);
    }

    /// <summary>A made-up calm beat, so the style cards show what they do before any music plays.</summary>
    private SoundFrame DemoSound()
    {
        double t = Seconds;
        float Wave(double speed, double shift) => (float)(0.5 + 0.45 * Math.Sin(t * speed + shift));
        return new()
        {
            IsSilent = false, Beats = (int)(t / 1.2), Bass = MathF.Exp(-(float)(t % 1.2) * 2),
            LowMid = Wave(1.7, 0), HighMid = Wave(2.1, 2), Treble = Wave(2.6, 4), Energy = Wave(0.8, 1), Left = Wave(1.3, 0), Right = Wave(1.3, 2.6),
        };
    }

    private static GridViewItem MakeCardItem(CanvasControl canvas, string title, string description)
    {
        var name = new TextBlock { Text = title, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(12, 0, 0, 8), VerticalAlignment = VerticalAlignment.Bottom };
        var card = new Border { CornerRadius = new(8), Height = 92, Child = new Grid { Children = { canvas, name } } };
        var item = new GridViewItem { Content = card, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new(0, 0, 8, 8) };
        AutomationProperties.SetName(item, title);
        ToolTipService.SetToolTip(item, description);
        return item;
    }

    private static GridViewItem MakeSwatch(Palette palette)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
        for (int i = 0; i <= 8; i++)
        {
            var c = palette.At(i / 8f * 0.85f);
            brush.GradientStops.Add(new() { Offset = i / 8.0, Color = Color.FromArgb(255, c.R, c.G, c.B) });
        }
        var swatch = new Border { Width = 56, Height = 32, CornerRadius = new(6), Background = brush };
        var item = new GridViewItem { Content = swatch };
        AutomationProperties.SetName(item, palette.Name + " palette");
        ToolTipService.SetToolTip(item, palette.Name);
        return item;
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Gallery.SelectedIndex >= 0) Load(Presets.All[Gallery.SelectedIndex]);
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        if (MusicOn) LoadMusic(new MusicSettings { Style = _music.Settings.Style });
        else Load(Presets.All[Gallery.SelectedIndex]);
    }

    private bool MusicOn => Modes.SelectedItem == MusicMode;

    private void OnModeChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_music is null) return; // still starting
        MusicPanel.Visibility = SoundStatus.Visibility = MusicOn ? Visibility.Visible : Visibility.Collapsed;
        Gallery.Visibility = MusicOn ? Visibility.Collapsed : Visibility.Visible;
        if (MusicOn)
        {
            LoadMusic(_music.Settings);
            _player.PlayMusic(_music);
        }
        else Load(_player.Profile);
    }

    private void OnStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Styles.SelectedIndex < 0 || !MusicOn) return;
        _player.StartCrossfade();
        LoadMusic(_music.Settings with { Style = MusicStyles[Styles.SelectedIndex].Style });
    }

    /// <summary>Music uses the same controls as presets, under the names that fit it.</summary>
    private void LoadMusic(MusicSettings settings)
    {
        _loadingControls = true;
        if (settings.Palette != _music.Settings.Palette) _player.StartCrossfade();
        _music.Settings = settings;
        var style = MusicStyles.First(s => s.Style == settings.Style);
        (PresetName.Text, PresetDescription.Text) = (style.Name, style.Description);
        (Speed.Header, Softness.Header) = ("Sensitivity", "Smoothness");
        (Speed.Maximum, Speed.Minimum) = (MusicSettings.MaxSensitivity, MusicSettings.MinSensitivity);
        SelectPalette(settings.Palette);
        Speed.Value = settings.Sensitivity;
        Brightness.Value = settings.Brightness * 100;
        Softness.Value = settings.Smoothness * 100;
        _loadingControls = false;
        ShowSound();
    }

    private void ShowSound()
    {
        string text = _sound.State switch
        {
            SoundState.NoOutput => "No speakers or headphones found.",
            SoundState.Unavailable => "Can't hear the sound right now. An app may be using the speakers on its own.",
            SoundState.Listening when !_sound.Latest.IsSilent => "Following your music.",
            _ => "Play some music to start.",
        };
        if (SoundStatus.Text != text) SoundStatus.Text = text;
    }

    private void OnDrawSpectrum(CanvasControl sender, CanvasDrawEventArgs args) =>
        _spectrum.Draw(sender, args.DrawingSession, (float)sender.ActualWidth, (float)sender.ActualHeight, _sound.Latest, _music.Settings);

    private void OnStylesSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Styles.ItemsPanelRoot is ItemsWrapGrid grid) grid.ItemWidth = Math.Floor((e.NewSize.Width - 2) / MusicStyles.Length);
    }

    private void SelectPalette(string name) => Palettes.SelectedIndex = Palette.BuiltIn.ToList().FindIndex(p => p.Name == name);

    private void Load(Profile preset)
    {
        _loadingControls = true;
        PresetName.Text = preset.Name;
        PresetDescription.Text = preset.Description;
        (Speed.Header, Softness.Header) = ("Speed", "Softness");
        (Speed.Minimum, Speed.Maximum) = (0.25, 2);
        SelectPalette(preset.Palette);
        Speed.Value = preset.Speed;
        Brightness.Value = preset.Brightness * 100;
        Softness.Value = preset.Softness * 100;
        _loadingControls = false;
        _player.Play(preset, crossfade: true);
    }

    private void OnPaletteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || Palettes.SelectedIndex < 0) return;
        if (MusicOn) LoadMusic(_music.Settings with { Palette = Palette.BuiltIn[Palettes.SelectedIndex].Name });
        else
            _player.Play(_player.Profile with { Palette = Palette.BuiltIn[Palettes.SelectedIndex].Name }, crossfade: true);
    }

    private void OnTuned(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loadingControls || _player is null) return;
        if (MusicOn)
        {
            _music.Settings = _music.Settings with
            {
                Sensitivity = (float)Speed.Value,
                Brightness = (float)Brightness.Value / 100,
                Smoothness = (float)Softness.Value / 100,
            };
            return;
        }
        _player.Play(_player.Profile with
        {
            Speed = (float)Speed.Value,
            Brightness = (float)Brightness.Value / 100,
            Softness = (float)Softness.Value / 100,
        }, crossfade: false);
    }

    private void OnGallerySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Gallery.ItemsPanelRoot is ItemsWrapGrid grid) grid.ItemWidth = Math.Floor((e.NewSize.Width - 2) / CardsPerRow);
    }
}
