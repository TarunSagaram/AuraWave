using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using AuraWave.Core;

namespace AuraWave.LightTest;

/// <summary>Keeps one steady color for 10 minutes and logs every time Windows gives or takes control.</summary>
internal sealed partial class HoldForm : TestForm
{
    private static readonly RgbColor Teal = new(0, 160, 140);
    private static readonly TimeSpan Duration = Program.Simulated ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(10);

    private sealed record Entry(DateTime Time, double Seconds, string Event, bool Available, bool InFront);

    private readonly List<Entry> _log = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly string _path = Program.ResultPath("hold");
    private readonly Button _stayed, _changed;
    private bool _available, _inFront, _finished;
    private TimeSpan _last, _background, _backgroundInControl;

    public HoldForm(ILampDevice device) : base(device, "AuraWave light test: hold")
    {
        Heading.Text = "Holding teal";
        _stayed = MakeButton("It stayed teal", (_, _) => Finish("stayed teal"));
        _changed = MakeButton("It changed", (_, _) => Finish("changed"));
        _stayed.Enabled = _changed.Enabled = false;
        Controls.Add(Info);
        Controls.Add(Heading);
        Controls.Add(MakeRow(_stayed, _changed));
        Lights.SetAll(Teal);
        _available = device.IsAvailable;
        _inFront = IsInFront();
        Log("start, package " + (Program.PackageName() ?? "none"));
        // Raised on another thread; also covers changes too short for the timer to notice.
        device.AvailabilityChanged += (_, _) =>
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(() => Log("AvailabilityChanged event"));
        };
    }

    protected override void OnLightTick()
    {
        if (_finished) return;
        TimeSpan now = _clock.Elapsed;
        if (!_inFront)
        {
            _background += now - _last;
            if (Lights.InControl) _backgroundInControl += now - _last;
        }
        _last = now;

        if (Device.IsAvailable != _available) { _available = !_available; Log("IsAvailable is now " + _available); }
        if (IsInFront() != _inFront) { _inFront = !_inFront; Log(_inFront ? "window in front" : "window in background"); }

        var left = Duration - now;
        if (left <= TimeSpan.Zero)
        {
            _finished = true; // the color keeps being held until the question is answered
            Log("time finished");
            Heading.Text = "Time is up";
            Info.Text = $"In the background for {_background:mm\\:ss}, with control for {_backgroundInControl:mm\\:ss} of it.\n\nDid the lights stay teal the whole time?";
            _stayed.Enabled = _changed.Enabled = true;
            return;
        }
        Info.Text = $"Time left: {left:mm\\:ss}\nWindows gives AuraWave the lights: {(_available ? "yes" : "no")}\n"
            + $"In the background: {_background:mm\\:ss}, with control: {_backgroundInControl:mm\\:ss}\n\n"
            + "Click another app and use the laptop normally. Keep this window open.";
    }

    private void Log(string what)
    {
        _log.Add(new Entry(DateTime.Now, Math.Round(_clock.Elapsed.TotalSeconds, 2), what, Device.IsAvailable, IsInFront()));
        Save(null);
    }

    private void Finish(string seen)
    {
        Save(seen);
        StopLights();
        MessageBox.Show(this, $"Saved to:\n{_path}", Text);
        Close();
    }

    private void Save(string? seen) => File.WriteAllText(_path, JsonSerializer.Serialize(new
    {
        Color = Teal.ToString(),
        Finished = _finished,
        BackgroundSeconds = Math.Round(_background.TotalSeconds, 1),
        BackgroundInControlSeconds = Math.Round(_backgroundInControl.TotalSeconds, 1),
        PersonSaw = seen,
        Log = _log,
    }, new JsonSerializerOptions { WriteIndented = true }));

    private static bool IsInFront()
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == Environment.ProcessId;
    }

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
}
