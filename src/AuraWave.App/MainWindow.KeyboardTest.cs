using AuraWave.Core;
using AuraWave.Windows;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace AuraWave.App;

// The guided test of the real keyboard. Nothing is sent to it before Start is clicked here.
public sealed partial class MainWindow
{
    private KeyboardTest? _test;
    private SleepWatcher? _sleep;
    private ExactTiming? _timing;
    private static readonly string[] Unsure = ["Insert", "End"];
    private bool _testOpen, _startingTest, _shortTest;
    private string _testSaved = "";
    private string? _testNote;
    private (int, int, TestStage)? _testShown;

    private static bool Pretend => App.Fake != FakeLights.None;

    private void OnOpenKeyboardTest(object sender, RoutedEventArgs e) => OpenTest(false);
    private void OnOpenKeyCheck(object sender, RoutedEventArgs e) => OpenTest(true);

    private void OpenTest(bool shortTest)
    {
        _shortTest = shortTest;
        LightMyKeyboard.IsOn = false; // the test needs the keyboard for itself
        _testOpen = true;
        (_test, _testNote, _testSaved, _testShown) = (null, null, "", null);
        TestPanel.Visibility = Visibility.Visible;
        // Keys pressed in this window during the walk. Marked as handled, so Tab, Space and the like don't work the buttons.
        Root.PreviewKeyDown += OnTestKey;
        if (shortTest)
        {
            ShowTest("Before you start", "Which one is Ins, and which is End?", "Two lights come on one after the other, dim, while all other keys are dark. Press each key that lights up. Then the keyboard gets its own lights back.",
                ("Start", StartTest, true), ("Back to AuraWave", CloseTest, false));
            return;
        }
        ShowTest("Before you start", "Try live colors on your keyboard",
            "This is new and has been tried on just one Kreo Hive 75, so each keyboard is tested before AuraWave lights it.\n\nWatch your keyboard, with this window in front. First only Esc lights up, dim. Then you press each key that lights up, and at the end AuraWave checks how fast it can go. "
            + "All other keys are dark during the test.\n\nStop gives the keyboard its own lights back at any time. If it ever behaves oddly, press Stop, then unplug it and plug it back in. "
            + "Nothing is saved in the keyboard.",
            ("Start", StartTest, true), ("Back to AuraWave", CloseTest, false));
    }

    private async void StartTest()
    {
        if (_startingTest) return;
        _startingTest = true;
        KeyboardPort? port = null;
        try { port = Pretend ? new FakeKreoPort() : await Task.Run(KreoFinder.Open); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { _startingTest = false; }
        if (!_testOpen) { port?.Dispose(); return; }
        if (port is null)
        {
            ShowTest("Not started", "The keyboard wasn't found", "Check that the Kreo Hive is plugged in with its cable and that no other lighting program for it is open. Nothing was sent.",
                ("Try again", StartTest, true), ("Back to AuraWave", CloseTest, false));
            return;
        }
        _timing = new ExactTiming();
        try { _sleep ??= new SleepWatcher(KreoKeyboard.StopAll); }
        catch (System.ComponentModel.Win32Exception) { } // sleep also makes the keyboard drop live colors by itself
        _test = new KeyboardTest(port, only: _shortTest ? Unsure : null);
        ShowStage();
    }

    private void TickKeyboardTest(bool visible)
    {
        if (_test is not { Running: true }) return;
        if (!visible) { _testNote = "The window was minimized, so the test stopped."; _test.Stop(); }
        _test.Tick();
        ShowStage();
        if (_frame % 4 == 0) TestKeys.Invalidate();
    }

    /// <summary>Puts the current step on the screen, if it isn't there already.</summary>
    private void ShowStage()
    {
        if (_test is not { } t) return;
        if (!t.Running) { FinishTest(); return; }
        var now = (t.Progress.Done, t.Progress.All, t.Stage);
        if (_testShown == now) return;
        _testShown = now;
        switch (t.Stage)
        {
            case TestStage.FirstKey:
                ShowTest("Step 1 of 3", "Look at the Esc key", "It should glow in a dim teal within a second or two. All other keys should be dark. What do you see?",
                    ("It lit", () => t.AnswerFirstKey(true, "It lit"), true), ("Nothing happened", () => t.AnswerFirstKey(false, "Nothing happened"), false),
                    ("Something else happened", () => t.AnswerFirstKey(false, "Something else happened"), false));
                break;
            case TestStage.KeyWalk:
                if (_shortTest)
                {
                    ShowTest($"Key {t.Progress.Done + 1} of 2", "Press the key that is lit", "It should be Ins or End, and takes a second to light up. Press the one you see.", ("Nothing is lit", t.NothingLit, false));
                    break;
                }
                ShowTest("Step 2 of 3", "Press the key that is lit",
                    (t.ExpectedKey is { } key ? $"I expect {key}, but press whichever key is really lit. " : "Press whichever key is lit. ")
                    + "If you can't press it here, such as Fn or the Windows key, click it in the picture.",
                    ("Nothing is lit", t.NothingLit, false), ("Not in the picture", t.Skip, false), ("Back", t.Back, false), ("Go to the speed check", t.SkipToSpeedCheck, false));
                break;
            case TestStage.OtherLights:
                ShowTest("Step 2 of 3", "Is any key lit now?", "Every light that hasn't had its turn is on together. If all keys are dark, the map is complete.",
                    ("All dark", () => t.AnswerOtherLights(false), true), ("Some are lit", () => t.AnswerOtherLights(true), false));
                break;
            case TestStage.SpeedCheck:
                ShowTest("Step 3 of 3", $"Checking {t.SpeedNow} updates a second", "A slow, dim wave runs over the keys. This takes under a minute and stops by itself at the first sign that the keyboard can't keep up.");
                break;
        }
    }

    private void FinishTest()
    {
        if (_test is not { } t || _testShown is null) return;
        var r = t.Result;
        if (_shortTest) { FinishKeyCheck(t, r); return; }
        string end = (r.LightsHandedBack ? "The keyboard has its own lights back. " : "The keyboard didn't confirm that it has its own lights back. If they look wrong, unplug it and plug it back in. ") + SaveTest(r);
        _testShown = null;
        if (r.Passed) UseResult(r);
        ShowKeyboardParts();
        if (t.Stage == TestStage.Finished && t.BestSpeed > 0) DeskRate.Value = Math.Clamp(t.BestSpeed * 4 / 5, Desk.MinRate, Desk.MaxRate); // a fifth below what it can do
        ReleaseTest();
        string problem = _testNote ?? t.Problem switch
        {
            KeyboardFault.NoAnswer => "The keyboard didn't answer in time, so I stopped.",
            KeyboardFault.Refused => "The keyboard refused a message, so I stopped.",
            KeyboardFault.Unplugged => "The keyboard was unplugged. After plugging it back in, its own lights return.",
            KeyboardFault.AppStalled => "AuraWave was held up for a moment, so I stopped.",
            _ => r.FirstKey is not (null or "It lit") ? $"You answered: {r.FirstKey}." : "",
        };
        if (t.Stage == TestStage.Finished)
            ShowTest("Done", "Your keyboard works with live colors", (r.Keys.Count == 0 ? "The key walk was skipped, so the key map is still a guess. " : $"{r.Keys.Count} keys matched. ")
                + (t.BestSpeed == 0 ? "It couldn't keep up with even the slowest speed. " : $"Steady at {t.BestSpeed} updates a second. ") + end, ("Back to AuraWave", CloseTest, true));
        else
            ShowTest("Stopped", "The test has stopped", $"{problem} {end}".Trim(), ("Start again", StartTest, false), ("Back to AuraWave", CloseTest, true));
        TestKeys.Invalidate();
    }

    private void FinishKeyCheck(KeyboardTest t, KeyboardTestResult r)
    {
        _testShown = null;
        ReleaseTest();
        bool found = t.Stage == TestStage.Finished && r.Keys.Count == 2 && Unsure.All(r.Keys.Values.Contains) && _goodTest is not null;
        if (found)
        {
            var whole = _goodTest!.With(r.Keys, r.Date);
            SaveTest(whole);
            UseResult(whole);
            ShowKeyboardParts();
        }
        string back = r.LightsHandedBack ? "The keyboard has its own lights back." : "The keyboard didn't confirm that it has its own lights back. If they look wrong, unplug it and plug it back in.";
        if (found) ShowTest("Done", "Now every key is in its place", back, ("Back to AuraWave", CloseTest, true));
        else ShowTest("Not finished", "That didn't settle it", "I need one press of Ins and one of End, each while it is lit. Nothing was changed. " + back, ("Start again", StartTest, true), ("Back to AuraWave", CloseTest, false));
        TestKeys.Invalidate();
    }

    private static string SaveTest(KeyboardTestResult result)
    {
        string folder = AppId.DataFolder(Pretend), name = $"Keyboard test {result.Date:yyyy-MM-dd HH.mm.ss}.json";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name), result.ToJson());
            return $"Results: Documents, AuraWave, \u201C{name}\u201D.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "The results couldn't be saved."; }
    }

    private void OnTestStop(object sender, RoutedEventArgs e)
    {
        if (_test is not { Running: true }) { CloseTest(); return; }
        _testNote = "You pressed Stop.";
        _test.Stop();
        ShowStage();
    }

    private void CloseTest()
    {
        StopKeyboardTest();
        _testOpen = false;
        Root.PreviewKeyDown -= OnTestKey;
        TestPanel.Visibility = Visibility.Collapsed;
        OpenKeyboardTest.Focus(FocusState.Programmatic);
    }

    private void StopKeyboardTest()
    {
        if (_test is { Running: true }) { _test.Stop(); if (!_shortTest) SaveTest(_test.Result); }
        ReleaseTest();
        _test = null;
        _sleep?.Dispose();
        _sleep = null;
    }

    private void ReleaseTest()
    {
        _test?.Dispose();
        _timing?.Dispose();
        _timing = null;
    }

    private void OnTestKey(object sender, KeyRoutedEventArgs e)
    {
        if (_test is not { Stage: TestStage.KeyWalk }) return;
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown) return;
        PressTestKey(KeyName(e));
    }

    /// <summary>Tab comes without its position code, so that one is looked up.</summary>
    private static string KeyName(KeyRoutedEventArgs e) =>
        KeyNames.FromScanCode(e.KeyStatus.ScanCode is not 0 and var code ? code : MapVirtualKey((uint)e.Key, 0), e.KeyStatus.IsExtendedKey);

    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint key, uint kind);

    private void OnTestKeyClicked(object sender, PointerRoutedEventArgs e)
    {
        if (_test?.Stage == TestStage.KeyWalk && KeyboardRenderer.KeyAt(TestBody, KeyboardLayout.Compact75, e.GetCurrentPoint(TestKeys).Position) is { } key) PressTestKey(key.Name);
    }

    private void PressTestKey(string key)
    {
        if (!_test!.Press(key) && _test.Keys.Values.Contains(key)) TestText.Text = $"{key} already has a light. If it really is lit again, press it once more.";
        ShowStage();
    }

    private Rect TestBody => KeyboardRenderer.Fit(new Rect(0, 12, TestKeys.ActualWidth, Math.Max(0, TestKeys.ActualHeight - 44)), KeyboardLayout.Compact75);

    /// <summary>Green for keys that are matched, teal for the key that should be lit now.</summary>
    private void OnDrawTestKeys(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var keys = KeyboardLayout.Compact75.Keys;
        var matched = _test?.Keys.Values.ToHashSet() ?? [];
        string? expected = _shortTest ? null : _test?.ExpectedKey; // in the short check it isn't known
        var colors = keys.Select(k => k.Name == expected ? new RgbColor(0, 230, 230) : matched.Contains(k.Name) ? new RgbColor(30, 150, 80) : new RgbColor(92, 96, 110)).ToArray();
        KeyboardRenderer.Draw(sender, args.DrawingSession, TestBody, KeyboardLayout.Compact75, colors, Pretend ? "Pretend keyboard: nothing real is lit" : "Picture of your keyboard", names: true);
    }

    private void ShowTest(string step, string title, string text, params (string Text, Action Run, bool Main)[] buttons)
    {
        (TestStep.Text, TestTitle.Text, TestText.Text) = (step, title, text);
        bool running = _test is { Running: true };
        TestStop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        TestProgress.Visibility = running && _test!.Stage is TestStage.KeyWalk or TestStage.SpeedCheck ? Visibility.Visible : Visibility.Collapsed;
        if (running) (TestProgress.Maximum, TestProgress.Value) = (Math.Max(1, _test!.Progress.All), _test.Progress.Done);
        // The same buttons stay in place from key to key, so they keep the focus and don't flicker.
        if (TestButtons.Children.OfType<Button>().Select(b => (string)b.Content).SequenceEqual(buttons.Select(b => b.Text)) && running) return;
        TestButtons.Children.Clear();
        foreach (var (label, run, main) in buttons)
        {
            var button = new Button { Content = label, MinWidth = 130, Height = 44, FontSize = 15 };
            if (main) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => { run(); ShowStage(); };
            TestButtons.Children.Add(button);
        }
        if (TestButtons.Children.OfType<Button>().FirstOrDefault() is { } first) first.Loaded += (_, _) => first.Focus(FocusState.Programmatic);
    }
}
