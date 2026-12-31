namespace AuraWave.Core;

public enum KeyboardLightState { Off, Connecting, On, Paused }

/// <summary>
/// The switch between AuraWave and a real keyboard. The keyboard is opened only while the switch is on. Colors go
/// through its own limiter, which starts dark. Unplugging, sleep and a held-up app only pause it: once the keyboard is
/// back it carries on. If the keyboard itself objects, the switch goes off. Call everything but
/// <see cref="Sleep"/> and <see cref="Wake"/> from one thread.
/// </summary>
public sealed class KeyboardLights(Func<KeyboardPort?> open, TimeProvider? time = null) : IDisposable
{
    /// <summary>How long the keyboard must be back before it is lit again, so that nothing can blink on and off quickly.</summary>
    public static readonly TimeSpan ResumeAfter = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WakeAnyway = TimeSpan.FromSeconds(20), LongestStep = TimeSpan.FromMilliseconds(60);
    private const int MostPauses = 4; // in one minute

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<long> _pauses = [];
    private KeyboardMap? _map;
    private Task<KeyboardPort?>? _opening;
    private KreoKeyboard? _keyboard;
    private LightingSession? _session;
    private TimeSpan _back;
    private long _last, _lastStep;
    private int _tries;
    private volatile bool _asleep;

    public KeyboardLightState State { get; private set; }

    /// <summary>Why it went off by itself: Unplugged also stands for a keyboard that can't be opened. None after a normal switch-off.</summary>
    public KeyboardFault Problem { get; private set; }

    /// <summary>Whether the keyboard confirmed, the last time it was let go, that it has its own lights back.</summary>
    public bool HandedBack { get; private set; }

    public void TurnOn(KeyboardMap map)
    {
        TurnOff();
        (_map, _asleep, _tries, _last) = (map, false, 0, _time.GetTimestamp());
        _pauses.Clear();
        State = KeyboardLightState.Connecting;
        _opening = Task.Run(open);
    }

    /// <summary>Gives the keyboard its own lights back.</summary>
    public void TurnOff()
    {
        Release();
        (State, Problem) = (KeyboardLightState.Off, KeyboardFault.None);
    }

    /// <summary>The laptop is about to sleep: gives the lights back before returning. From any thread.</summary>
    public void Sleep()
    {
        _asleep = true;
        KreoKeyboard.StopAll();
    }

    public void Wake() => _asleep = false;

    /// <summary>Call often.</summary>
    /// <param name="keys">The wanted color of every key.</param>
    /// <param name="plugged">Whether the keyboard is plugged in.</param>
    /// <param name="interval">Shortest time between two updates.</param>
    /// <param name="laptopStep">Whether the laptop's lights just got a new step, so the keyboard takes its own at the same moment. Null if they are not in use.</param>
    public void Tick(ReadOnlySpan<RgbColor> keys, bool plugged, float brightness, TimeSpan interval, bool? laptopStep = null)
    {
        if (State == KeyboardLightState.Off) return;
        long now = _time.GetTimestamp();
        var step = _time.GetElapsedTime(_last, now);
        _last = now;

        if (_keyboard is null) { Connect(plugged, step < TimeSpan.FromMilliseconds(100) ? step : TimeSpan.FromMilliseconds(100)); return; }
        if (!_keyboard.IsAvailable) { Stopped(_keyboard.Fault, now); return; }

        if (laptopStep == false && _time.GetElapsedTime(_lastStep, now) < LongestStep) return;
        _keyboard.Interval = interval;
        for (int slot = 0; slot < KreoPacket.Slots; slot++)
        {
            var c = _map!.KeyOfSlot[slot] is >= 0 and var key ? keys[key] : RgbColor.Black;
            _session!.SetTarget(slot, new((byte)(c.R * brightness), (byte)(c.G * brightness), (byte)(c.B * brightness)));
        }
        _session!.Tick();
        if (_session.Stepped) _lastStep = now;
        if (_session.InControl) State = KeyboardLightState.On;
    }

    private void Connect(bool plugged, TimeSpan step)
    {
        if (_opening is null)
        {
            // Asleep is normally ended by Windows' message. If that never comes, being awake this long is proof enough.
            _back = plugged ? _back + step : TimeSpan.Zero;
            if (_back < (_asleep ? WakeAnyway : ResumeAfter)) return;
            _asleep = false;
            _opening = Task.Run(open);
            return;
        }
        if (!_opening.IsCompleted) return;
        var port = _opening.IsCompletedSuccessfully ? _opening.Result : null;
        _opening = null;
        if (port is null)
        {
            if (++_tries >= 5) Fail(KeyboardFault.Unplugged); else Pause();
            return;
        }
        if (_asleep) { port.Dispose(); Pause(); return; }
        _tries = 0;
        _keyboard = new KreoKeyboard(port);
        _session = new LightingSession(_keyboard, time: _time);
        State = KeyboardLightState.Connecting;
        if (_asleep) _keyboard.Dispose(); // sleep came in just now
    }

    private void Stopped(KeyboardFault fault, long now)
    {
        _pauses.RemoveAll(p => _time.GetElapsedTime(p, now) > TimeSpan.FromMinutes(1));
        _pauses.Add(now);
        if (fault is KeyboardFault.NoAnswer or KeyboardFault.Refused || _pauses.Count >= MostPauses) Fail(fault); else Pause();
    }

    private void Pause()
    {
        Release();
        (State, _back) = (KeyboardLightState.Paused, TimeSpan.Zero);
    }

    private void Fail(KeyboardFault fault)
    {
        Release();
        (State, Problem) = (KeyboardLightState.Off, fault == KeyboardFault.None ? KeyboardFault.AppStalled : fault);
    }

    private void Release()
    {
        _opening?.ContinueWith(t => t.Result?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        _session?.Dispose();
        _keyboard?.Dispose();
        if (_keyboard is not null) HandedBack = _keyboard.HandedBack;
        (_opening, _session, _keyboard) = (null, null, null);
    }

    public void Dispose() => TurnOff();
}
