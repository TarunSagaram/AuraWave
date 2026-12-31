using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace AuraWave.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App() => InitializeComponent();

    /// <summary>For trying the window without touching any light: --fake-lights, or --fake-lights=kept to act as if ranked first.</summary>
    internal static FakeLights Fake { get; } =
        Environment.GetCommandLineArgs().Contains("--fake-lights=kept") ? FakeLights.KeptInBackground
        : Environment.GetCommandLineArgs().Contains("--fake-lights") ? FakeLights.LostInBackground
        : FakeLights.None;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Opening AuraWave again shows the copy already running next to the clock.
        var main = AppInstance.FindOrRegisterForKey(Fake == FakeLights.None ? "AuraWave" : "AuraWave-fake");
        if (!main.IsCurrent)
        {
            AllowSetForegroundWindow(main.ProcessId);
            await main.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Environment.Exit(0);
        }
        _window = new MainWindow();
        main.Activated += (_, _) => _window.DispatcherQueue.TryEnqueue(_window.BringToFront);
        _window.Activate();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
