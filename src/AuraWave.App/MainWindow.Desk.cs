using System.ComponentModel;
using AuraWave.Core;
using AuraWave.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace AuraWave.App;

// The keyboard next to the laptop: where it stands, how the two work together, painting its keys, and typing effects.
public sealed partial class MainWindow
{
    /// <summary>What the controls showed for one device, while each has a look of its own.</summary>
    private sealed record View(SelectorBarItem Mode, Profile LastBuiltIn, int Gallery, UserFile? Selected, EditHistory<Profile> Edit, Profile? Saved, UserFile? Editing, string LookName, int Layer);

    private readonly View?[] _views = new View?[2];
    private Desk _desk = new();
    private bool _deskReady;
    private RgbColor _brush = new(255, 60, 140);
    private Key? _lastPainted;
    private int _stroke;
    private bool _painting;
    private KeyPlaces? _keyPlaces;
    private KeyboardWatcher _watcher = null!; // set while starting
    private Settled _plug = null!;
    private bool _connected;
    private KeyboardTestResult? _goodTest; // the latest guided test that went well, and the key map from it
    private KeyboardMap? _map;
    private readonly KeyboardLights _keyboardLights;
    private SleepWatcher? _lightSleep;
    private KeyboardLightState _keyboardShown;
    private readonly LightsLog _keyboardLog = new(Pretend);
    private double _dock, _dockedAt; // 0 is away, 1 is on the desk

    private static string DeskFile => Path.Combine(AppId.DataFolder(Pretend), "desk.json");

    private void SetUpDesk()
    {
        try { if (File.Exists(DeskFile)) _desk = Desk.FromJson(File.ReadAllText(DeskFile)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        (DeskPlace.SelectedIndex, DeskSync.SelectedIndex, DeskRate.Value) = ((int)_desk.Place, (int)_desk.Sync, _desk.KeyboardRate);
        TypingChoice.SelectedIndex = 0;
        // With pretend lights a file stands for the plug, so plugging in and out can be tried without the keyboard.
        _watcher = Pretend
            ? new KeyboardWatcher(() => File.Exists(Path.Combine(AppId.DataFolder(true), "keyboard-plugged-in")), TimeSpan.FromMilliseconds(50))
            : new KeyboardWatcher(KreoFinder.IsConnected, TimeSpan.FromSeconds(5));
        _connected = _watcher.Connected;
        _plug = new Settled(_connected, TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(700));
        _dock = _connected ? 1 : 0;
        _player.SetPresent(1, _connected);
        if (SavedTest() is { } saved) UseResult(saved);
        DeskBrightness.Value = Math.Round(_desk.KeyboardBrightness * 100);
        Toast.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => ShowKeyboardParts());
        _deskReady = true;
        SetKeyboardRate(_desk.KeyboardRate);
        ArrangeDesk();
        ShowKeyboardParts();
        ShowBrush();
        BrushPicker.Color = LaptopRenderer.ToColor(_brush);
        foreach (var (name, keys) in KeyboardLayout.Compact75.Groups)
        {
            var entry = new MenuFlyoutItem { Text = name };
            entry.Click += (_, _) => { _stroke++; Paint(keys); };
            PaintGroups.Items.Add(entry);
        }
        Root.PreviewKeyDown += (_, e) =>
        {
            // With pretend lights the app doesn't listen outside its own window.
            if (Pretend && _connected && !_testOpen && !e.KeyStatus.WasKeyDown) _player.Press(KeyName(e));
        };
    }

    private void OnDeskChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_deskReady || DeskPlace.SelectedIndex < 0 || DeskSync.SelectedIndex < 0) return;
        _desk = _desk with { Place = (KeyboardPlace)DeskPlace.SelectedIndex, Sync = (SyncMode)DeskSync.SelectedIndex };
        ArrangeDesk();
        SaveDesk();
    }

    private void OnDeskRate(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_deskReady) return;
        SetKeyboardRate((int)DeskRate.Value);
        SaveDesk();
    }

    // Plugging in and out

    /// <summary>Brings the keyboard onto the desk when it is plugged in, and takes it away when it is unplugged.</summary>
    private void FollowPlug(bool visible)
    {
        if (_plug.Update(_watcher.Connected))
        {
            _connected = _plug.Value;
            if (_connected) SetKeyboardRate(_desk.KeyboardRate); // comes up from dark
            else if (_player.Active == 1) ChooseDevice(0); // its own look is kept for next time
            _player.SetPresent(1, _connected);
            ArrangeDesk();
            ShowKeyboardParts();
            ShowStyles();
            ShowToast(_connected ? "Your Kreo Hive is plugged in. Hello, keyboard!"
                : "Keyboard unplugged. Your key colors are kept for next time.", InfoBarSeverity.Informational);
        }

        double now = Seconds, step = Math.Min(now - _dockedAt, 0.05) / 0.55, target = _connected ? 1 : 0;
        _dockedAt = now;
        if (_dock == target) return;
        _dock = !visible || !_animate ? target : _dock < target ? Math.Min(target, _dock + step) : Math.Max(target, _dock - step);
        PlaceLights();
        ShowKeyboardParts();
    }

    /// <summary>The way in and out, slow at both ends.</summary>
    private double Eased => _dock * _dock * (3 - 2 * _dock);

    /// <summary>Everything that only makes sense with the keyboard there.</summary>
    private void ShowKeyboardParts()
    {
        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        bool create = Modes.SelectedItem == CreateMode;
        KeyboardTools.Visibility = If(_connected);
        PaintPanel.Visibility = If(_connected && create);
        PaintArea.Visibility = If(_connected && _dock >= 1);
        KeyboardNote.Visibility = If(_connected && _dock >= 1 && !Toast.IsOpen); // a message takes its place for a moment
        LightKeyboard.Visibility = If(_map is null);
        CheckKeys.Visibility = If(_goodTest is not null && !Unsure.All(_goodTest.Keys.Values.Contains));
        KeyboardSwitch.Visibility = If(_connected && _map is not null || LightMyKeyboard.IsOn);
        KeyboardCaption.Text = create ? "Click or drag here to paint keys"
            : _keyboardLights.State switch
            {
                KeyboardLightState.On => "Your real keyboard shows this",
                KeyboardLightState.Connecting => "Connecting to your keyboard",
                KeyboardLightState.Paused => "Back in a moment",
                _ when _map is null => "Preview: your keyboard's own lights don't change",
                _ => "Preview. \u201CLight my keyboard\u201D shows it for real.",
            };
    }

    private void UseResult(KeyboardTestResult result) => (_goodTest, _map) = (result, KeyboardMap.From(result));

    /// <summary>The latest keyboard test on this laptop that went well.</summary>
    private static KeyboardTestResult? SavedTest()
    {
        try
        {
            var folder = new DirectoryInfo(AppId.DataFolder(Pretend));
            return !folder.Exists ? null : folder.EnumerateFiles("Keyboard test *.json").OrderByDescending(f => f.Name)
                .Select(f => KeyboardTestResult.FromJson(File.ReadAllText(f.FullName))).FirstOrDefault(r => r is { Passed: true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // Lighting the real keyboard. The switch is off at every start and only the user turns it on.

    private void OnLightMyKeyboard(object sender, RoutedEventArgs e)
    {
        if (LightMyKeyboard.IsOn && _map is not null)
        {
            try { _lightSleep ??= new SleepWatcher(_keyboardLights.Sleep, _keyboardLights.Wake); }
            catch (Win32Exception) { } // in sleep the keyboard also drops live colors by itself
            _keyboardLog.Write("keyboard switch on");
            _keyboardLights.TurnOn(_map);
        }
        else StopKeyboardLights();
        ShowKeyboardParts();
    }

    private void StopKeyboardLights()
    {
        if (_keyboardLights.State != KeyboardLightState.Off)
        {
            _keyboardLights.TurnOff();
            _keyboardLog.Write($"keyboard switch off, it has its own lights back: {(_keyboardLights.HandedBack ? "yes" : "not confirmed")}");
        }
        _lightSleep?.Dispose();
        _lightSleep = null;
    }

    private void TickKeyboardLights()
    {
        if (_pretendPort is not null) _pretendPort.Unplugged = !_watcher.Connected;
        _keyboardLights.Tick(_player.Requested(1), _connected, _desk.KeyboardBrightness, _desk.KeyboardInterval, _lights.Stepped);
        var state = _keyboardLights.State;
        if (state == _keyboardShown) return;
        _keyboardShown = state;
        if (state != KeyboardLightState.Off) _keyboardLog.Write($"keyboard {state}");
        else if (_keyboardLights.Problem != KeyboardFault.None) _keyboardLog.Write($"keyboard stopped: {_keyboardLights.Problem}");
        _tray.KeyboardOn = state != KeyboardLightState.Off;
        if (state == KeyboardLightState.Off && LightMyKeyboard.IsOn)
        {
            string why = _keyboardLights.Problem switch
            {
                KeyboardFault.Unplugged => "Your keyboard's lights couldn't be reached, so I turned them off here. Check the cable and that no other keyboard program is open.",
                KeyboardFault.AppStalled => "AuraWave was held up several times, so your keyboard has its own lights back.",
                _ => "Your keyboard didn't answer as expected, so I stopped lighting it. If it looks odd, unplug it and plug it back in.",
            };
            LightMyKeyboard.IsOn = false;
            ShowToast(why, InfoBarSeverity.Warning);
        }
        ShowKeyboardParts();
    }

    private FakeKreoPort? _pretendPort;

    private KeyboardPort? OpenKeyboard()
    {
        if (!Pretend) return KreoFinder.Open();
        return _watcher.Connected ? _pretendPort = new FakeKreoPort { Delay = TimeSpan.FromMilliseconds(2), KeepSent = false } : null;
    }

    private void OnDeskBrightness(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_deskReady) return;
        _desk = _desk with { KeyboardBrightness = (float)DeskBrightness.Value / 100 };
        SaveDesk();
    }

    /// <summary>The simulated keyboard gets a new speed. Its limiter starts afresh, so it fades in from dark.</summary>
    private void SetKeyboardRate(int rate)
    {
        _desk = _desk with { KeyboardRate = rate };
        DeskRate.Header = $"Keyboard updates a second: {rate}";
        _keyboard = SimulatedLampDevice.Keyboard(KeyboardLayout.Compact75, _desk.KeyboardInterval, keepHistory: false);
        _player.Replace(1, _keyboard);
    }

    private void ArrangeDesk()
    {
        bool separate = _desk.Sync == SyncMode.Separate;
        // Without the keyboard, the laptop shows the whole picture by itself.
        var (laptop, keyboard) = _connected ? _desk.Surfaces(KeyboardLayout.Compact75, _device.Lamps) : (null, null);
        _player.Arrange([laptop, keyboard], separate);
        if (!separate) Array.Clear(_views);
        ForDevice.Visibility = separate && _connected ? Visibility.Visible : Visibility.Collapsed;
        (ForLaptop.IsChecked, ForKeyboard.IsChecked) = (_player.Active == 0, _player.Active == 1);
        DeskHint.Text = _desk.Sync switch
        {
            SyncMode.OneSurface => "Waves and music run from one straight on to the other.",
            SyncMode.Matching => "Both show the whole look, each on its own.",
            _ => "Pick Laptop or Keyboard at the top right, then choose a look for it.",
        };
        PlaceLights();
    }

    private void SaveDesk()
    {
        try
        {
            Directory.CreateDirectory(AppId.DataFolder(Pretend));
            File.WriteAllText(DeskFile, _desk.ToJson());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // only a convenience
    }

    /// <summary>In Separate: which of the two the controls are for now.</summary>
    private void OnForDevice(object sender, RoutedEventArgs e)
    {
        ChooseDevice(ReferenceEquals(sender, ForKeyboard) ? 1 : 0);
    }

    private void ChooseDevice(int next)
    {
        (ForLaptop.IsChecked, ForKeyboard.IsChecked) = (next == 0, next == 1);
        if (next == _player.Active) return;
        var now = new View(Modes.SelectedItem, _lastBuiltIn, Gallery.SelectedIndex, _selected, _edit, _savedLook, _editing, LookName.Text, _layer);
        _views[_player.Active] = now;
        var view = _views[next] ?? now with { Edit = new(_edit.Current) };
        _player.Choose(next);
        _playingMusic = _player.PlaysMusic;
        _loadingControls = true;
        (_lastBuiltIn, Gallery.SelectedIndex) = (view.LastBuiltIn, view.Gallery);
        (_edit, _savedLook, _editing, LookName.Text, _layer) = (view.Edit, view.Saved, view.Editing, view.LookName, view.Layer);
        Mine.SelectedItem = Mine.Items.FirstOrDefault(i => (i as GridViewItem)?.Tag is UserFile f && f.Id == view.Selected?.Id);
        _loadingControls = false;
        if (Modes.SelectedItem == view.Mode) ShowMode();
        else Modes.SelectedItem = view.Mode;
    }

    // Painting keys

    private Dictionary<string, RgbColor> Painted => _edit.Current.KeyColors?.ToDictionary(k => k.Key, k => k.Value) ?? [];

    private void Paint(IEnumerable<Key> keys)
    {
        var painted = Painted;
        foreach (var key in keys)
            if (PaintTool.SelectedIndex == 3) painted.Remove(key.Name); else painted[key.Name] = _brush;
        UsePaint(painted, "paint" + _stroke);
    }

    private void UsePaint(Dictionary<string, RgbColor> painted, string? key)
    {
        var old = _edit.Current.KeyColors;
        if (painted.Count == (old?.Count ?? 0) && painted.All(p => old!.TryGetValue(p.Key, out var c) && c == p.Value)) return;
        _edit.Change(_edit.Current with { KeyColors = painted.Count == 0 ? null : painted }, key);
        _player.Play(_edit.Current, crossfade: false);
        ShowHistory();
    }

    private void OnPaintDown(object sender, PointerRoutedEventArgs e)
    {
        _painting = PaintArea.CapturePointer(e.Pointer);
        (_lastPainted, _stroke) = (null, _stroke + 1);
        PaintAt(e);
    }

    private void OnPaintMove(object sender, PointerRoutedEventArgs e) { if (_painting) PaintAt(e); }
    private void OnPaintUp(object sender, PointerRoutedEventArgs e) => _painting = false;

    private void PaintAt(PointerRoutedEventArgs e)
    {
        var body = new Rect(0, 0, PaintArea.Width, PaintArea.Height);
        var layout = KeyboardLayout.Compact75;
        if (KeyboardRenderer.KeyAt(body, layout, e.GetCurrentPoint(PaintArea).Position) is not { } key || key == _lastPainted) return;
        _lastPainted = key;
        Paint(PaintTool.SelectedIndex switch { 1 => layout.RowOf(key), 2 => layout.ColumnOf(key), _ => [key] });
    }

    private void OnClearPaint(object sender, RoutedEventArgs e) => UsePaint([], null);

    private void OnBrushColor(ColorPicker sender, ColorChangedEventArgs args)
    {
        _brush = new(args.NewColor.R, args.NewColor.G, args.NewColor.B);
        ShowBrush();
    }

    private void ShowBrush()
    {
        BrushSwatch.Background = new SolidColorBrush(LaptopRenderer.ToColor(_brush));
        AutomationProperties.SetName(BrushButton, $"Paint color, {_brush}");
    }

    // Typing effects

    private void OnTypingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_deskReady || TypingChoice.SelectedIndex < 0) return;
        _player.Typing.Style = (TypingStyle)TypingChoice.SelectedIndex;
        TypingButton.Content = TypingChoice.SelectedIndex == 0 ? "Typing" : "Typing: on";
        ListenToKeys(true);
    }

    /// <summary>Listens to key places only while a typing effect is on and there is something to show it on.</summary>
    private void ListenToKeys(bool showing)
    {
        bool wanted = showing && _connected && !Pretend && !_testOpen && _player.Typing.Style != TypingStyle.Off;
        if (wanted == _keyPlaces is not null) return;
        if (!wanted) { _keyPlaces!.Dispose(); _keyPlaces = null; return; }
        try { _keyPlaces = new KeyPlaces(WinRT.Interop.WindowNative.GetWindowHandle(this), (code, extended) => _player.Press(KeyNames.FromScanCode(code, extended))); }
        catch (Win32Exception)
        {
            TypingChoice.SelectedIndex = 0;
            ShowToast("Windows didn't allow typing effects right now.", InfoBarSeverity.Warning);
        }
    }
}
