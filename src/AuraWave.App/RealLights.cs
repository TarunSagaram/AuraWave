using System.Diagnostics;
using System.Runtime.InteropServices;
using AuraWave.Core;
using AuraWave.Windows;

namespace AuraWave.App;

internal enum LightState { Off, Connecting, InControl, TakenInBackground, Refused, NotFound, Failed }

/// <summary>Whether Windows lets AuraWave keep the lights while another window is in front, judged by what happened last time.</summary>
internal enum BackgroundAccess { NotSeenYet, Keeps, Loses }

internal enum FakeLights { None, LostInBackground, KeptInBackground }

/// <summary>
/// The switch between AuraWave and the laptop's lights. The device is opened only when the switch is turned on
/// and let go when it is turned off. Colors go through this device's own limiter, which starts dark and fades in.
/// </summary>
internal sealed class RealLights(FakeLights fake)
{
    private static readonly TimeSpan JudgeAfter = TimeSpan.FromSeconds(2), SummaryEvery = TimeSpan.FromMinutes(10);

    private readonly LightsLog _log = new(fake != FakeLights.None);
    private readonly Stopwatch _waiting = new(), _sinceTick = new(), _sinceSummary = new(), _inBackground = new();
    private ILampDevice? _device;
    private LightingSession? _session;
    private TimeSpan _background, _backgroundInControl;
    private int _attempt;
    private bool _wanted, _missing, _failed, _wasAvailable;

    public BackgroundAccess Background { get; private set; }

    public bool WindowInFront
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value) _inBackground.Reset(); else _inBackground.Restart();
            if (_device is SimulatedLampDevice device) device.IsAvailable = value || fake == FakeLights.KeptInBackground;
        }
    }

    /// <summary>Whether the lights took a new step in the last tick, or null while they aren't under control.</summary>
    public bool? Stepped => _session is { InControl: true } s ? s.Stepped : null;

    public LightState State =>
        !_wanted ? LightState.Off
        : _failed ? LightState.Failed
        : _missing ? LightState.NotFound
        : _session is { InControl: true } ? LightState.InControl
        : !WindowInFront && _device is { IsAvailable: false } ? LightState.TakenInBackground
        : _waiting.Elapsed < TimeSpan.FromSeconds(2) ? LightState.Connecting
        : LightState.Refused;

    public async Task TurnOnAsync()
    {
        TurnOff();
        _wanted = true;
        _waiting.Restart();
        int attempt = _attempt;
        ILampDevice? device = null;
        try
        {
            device = fake == FakeLights.None
                ? await LampArrayDevice.OpenLaptopAsync()
                : new SimulatedLampDevice(keepHistory: false) { IsAvailable = WindowInFront || fake == FakeLights.KeptInBackground };
        }
        catch (COMException) { }

        if (attempt != _attempt) { device?.Dispose(); return; } // switched off again while opening
        if (device is null)
        {
            _missing = true;
            _log.Write("switch on, but the lights were not found");
            return;
        }
        _device = device;
        _session = new LightingSession(device);
        _wasAvailable = device.IsAvailable;
        (_background, _backgroundInControl) = (TimeSpan.Zero, TimeSpan.Zero);
        _sinceTick.Restart();
        _sinceSummary.Restart();
        device.AvailabilityChanged += OnAvailabilityChanged;
        _log.Write($"switch on, package {(HasPackage ? "yes" : "no")}, {Describe(device.IsAvailable)}");
    }

    public void TurnOff()
    {
        _attempt++;
        if (_device is not null) { Summarize(); _log.Write("switch off, lights released"); }
        _wanted = _missing = _failed = false;
        Release();
    }

    public void Tick(ReadOnlySpan<RgbColor> colors)
    {
        if (_session is null || _device is null) return;
        Observe();
        for (int i = 0; i < Math.Min(colors.Length, _device.Lamps.Count); i++) _session.SetTarget(i, colors[i]);
        try { _session.Tick(); }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            _failed = true; // for example the device disappeared
            _log.Write($"lights stopped responding: {e.GetType().Name} 0x{e.HResult:X8}");
            Release();
        }
    }

    /// <summary>Background control needs the app to run as its registered package.</summary>
    public static bool HasPackage { get; } = FindPackage();

    private void Observe()
    {
        bool inControl = _session!.InControl, available = _device!.IsAvailable;
        if (inControl) _waiting.Restart();
        if (available != _wasAvailable)
        {
            _wasAvailable = available;
            _log.Write(Describe(available));
        }

        var step = _sinceTick.Elapsed;
        _sinceTick.Restart();
        if (!WindowInFront)
        {
            _background += step;
            if (inControl) _backgroundInControl += step;
            if (_inBackground.Elapsed > JudgeAfter)
            {
                var now = inControl ? BackgroundAccess.Keeps : BackgroundAccess.Loses;
                if (now != Background) _log.Write(now == BackgroundAccess.Keeps ? "keeps the lights in the background" : "does not have the lights in the background");
                Background = now;
            }
        }
        if (_sinceSummary.Elapsed >= SummaryEvery) { _sinceSummary.Restart(); Summarize(); }
    }

    private void Summarize() => _log.Write($"since switch on: {_background:hh\\:mm\\:ss} in the background, {_backgroundInControl:hh\\:mm\\:ss} of it with control");

    // Raised on another thread. Also records changes too short for Observe to notice.
    private void OnAvailabilityChanged(object? sender, EventArgs e) => _log.Write("Windows sent AvailabilityChanged");

    private string Describe(bool available) =>
        $"lights {(available ? "available" : "taken away")}, window {(WindowInFront ? "in front" : "in background")}";

    private void Release()
    {
        _session?.Dispose();
        if (_device is not null) _device.AvailabilityChanged -= OnAvailabilityChanged;
        _device?.Dispose();
        (_session, _device) = (null, null);
    }

    private static bool FindPackage()
    {
        try { return global::Windows.ApplicationModel.Package.Current is not null; }
        catch (InvalidOperationException) { return false; }
    }
}
