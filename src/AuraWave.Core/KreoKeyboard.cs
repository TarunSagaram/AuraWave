using System.Diagnostics;
using System.Numerics;

namespace AuraWave.Core;

public enum KeyboardFault { None, NoAnswer, Refused, Unplugged, AppStalled }

/// <summary>
/// A Kreo Hive keyboard as 128 numbered lights, not all of which have a key. Colors come in through
/// <see cref="Apply"/>, so only from the safety limiter. A thread of its own sends them, waits for each answer, and
/// stops at the first problem. However it stops, it hands the lights back to the keyboard first if it still can.
/// </summary>
public sealed class KreoKeyboard : ILampDevice
{
    public static readonly TimeSpan FastestInterval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMilliseconds(250);
    /// <summary>The keyboard goes back to its own effect when it hears nothing for a while, so steady colors are repeated.</summary>
    private static readonly TimeSpan KeepAlive = TimeSpan.FromMilliseconds(150);
    /// <summary>A working app sends a color at least once a second. If it goes quiet, the lights are handed back.</summary>
    private static readonly TimeSpan QuietLimit = TimeSpan.FromSeconds(3);

    private static readonly Lock OpenLock = new();
    private static readonly List<KreoKeyboard> Open = [];

    private readonly KeyboardPort _port;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _lock = new();
    private readonly List<double> _answerMs = [];
    private byte[]? _latest;
    private long _latestAt;
    private bool _fresh;
    private int _frames;
    private TimeSpan _interval = TimeSpan.FromMilliseconds(200);
    private volatile bool _stop, _repeat;

    public KreoKeyboard(KeyboardPort port)
    {
        _port = port;
        Lamps = Enumerable.Range(0, KreoPacket.Slots).Select(i => new LampInfo(i, new Vector3(i / 8, i % 8, 0) * KeyboardLayout.KeyPitch, "Control")).ToArray();
        lock (OpenLock) Open.Add(this);
        _thread = new Thread(Run) { IsBackground = true, Name = "Keyboard lights" };
        _thread.Start();
    }

    public string Name => "Kreo Hive RGB";
    public IReadOnlyList<LampInfo> Lamps { get; }
    public TimeSpan MinUpdateInterval => FastestInterval;
    public bool IsAvailable => !_stop;
    public event EventHandler? AvailabilityChanged;

    public KeyboardFault Fault { get; private set; }
    /// <summary>The first bytes of the last message that was not the expected answer, to find out what went wrong.</summary>
    public string? OddAnswer { get; private set; }
    /// <summary>True once the keyboard confirmed that it has its lights back.</summary>
    public bool HandedBack { get; private set; }

    /// <summary>Time from the start of one full update to the next. Starts slow, and is never faster than <see cref="FastestInterval"/>.</summary>
    public TimeSpan Interval
    {
        get { lock (_lock) return _interval; }
        set { lock (_lock) _interval = value > FastestInterval ? value : FastestInterval; }
    }

    /// <summary>Sends the current colors again at every interval even if they didn't change, to measure speed.</summary>
    public bool Repeat { get => _repeat; set => _repeat = value; }

    /// <summary>Full updates sent and the time each answer took, since the last call.</summary>
    public (int Frames, double[] AnswerMs) TakeStats()
    {
        lock (_lock)
        {
            var stats = (_frames, _answerMs.ToArray());
            _frames = 0;
            _answerMs.Clear();
            return stats;
        }
    }

    public void Apply(SafeFrame frame)
    {
        var table = new byte[KreoPacket.TableSize];
        for (int i = 0; i < KreoPacket.Slots; i++) (table[i * 3], table[i * 3 + 1], table[i * 3 + 2]) = (frame.Colors[i].R, frame.Colors[i].G, frame.Colors[i].B);
        lock (_lock) (_latest, _latestAt, _fresh) = (table, Stopwatch.GetTimestamp(), true);
        _wake.Set();
    }

    /// <summary>Hands the lights back and closes the keyboard. Safe to call more than once and from any thread.</summary>
    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(1.5));
    }

    /// <summary>For the moments when nothing else may get a chance to clean up: a crash, sleep, or the end of the app.</summary>
    public static void StopAll()
    {
        KreoKeyboard[] open;
        lock (OpenLock) open = [.. Open];
        foreach (var keyboard in open) keyboard._stop = true; // all at once, then wait for each
        foreach (var keyboard in open) keyboard.Dispose();
    }

    private void Run()
    {
        bool live = false;
        long lastFrame = 0, lastPacket = 0;
        byte[]? shown = null; // the part that keep-alive repeats
        try
        {
            while (!_stop)
            {
                byte[]? table;
                bool fresh;
                TimeSpan interval, quiet;
                lock (_lock) (table, fresh, interval, quiet) = (_latest, _fresh || _repeat, _interval, Stopwatch.GetElapsedTime(_latestAt));
                if (table is null) { _wake.WaitOne(20); continue; }
                if (quiet > QuietLimit) { Fault = KeyboardFault.AppStalled; break; }

                var sinceFrame = Stopwatch.GetElapsedTime(lastFrame);
                if (fresh && (lastFrame == 0 || sinceFrame >= interval))
                {
                    lastFrame = Stopwatch.GetTimestamp();
                    lock (_lock) if (_latest == table) _fresh = false;
                    for (int at = 0; at < table.Length && !_stop; at += KreoPacket.MaxData)
                    {
                        live = true; // even if this goes wrong, the keyboard may have heard it
                        if (!Exchange(KreoPacket.Live(at, table.AsSpan(at, Math.Min(KreoPacket.MaxData, table.Length - at))))) return;
                    }
                    shown = table[..KreoPacket.MaxData];
                    lastPacket = Stopwatch.GetTimestamp();
                    lock (_lock) _frames++;
                }
                else if (live && Stopwatch.GetElapsedTime(lastPacket) >= KeepAlive)
                {
                    // Colors that were sent before, so nothing changes. A new frame waits for its own turn.
                    if (shown is not null && !Exchange(KreoPacket.Live(0, shown))) return;
                    lastPacket = Stopwatch.GetTimestamp();
                }
                else
                {
                    // Until the next frame or keep-alive is due, or something new comes in.
                    var due = KeepAlive - Stopwatch.GetElapsedTime(lastPacket);
                    if (fresh && interval - sinceFrame < due) due = interval - sinceFrame;
                    _wake.WaitOne((int)Math.Clamp(Math.Ceiling(due.TotalMilliseconds), 1, 50));
                }
            }
        }
        catch (IOException) { Fault = KeyboardFault.Unplugged; }
        finally
        {
            _stop = true;
            var fault = Fault;
            if (live && fault != KeyboardFault.Unplugged)
                try { HandedBack = Exchange(KreoPacket.End()) || Exchange(KreoPacket.End()); }
                catch (IOException) { fault = KeyboardFault.Unplugged; }
            Fault = fault;
            _port.Dispose();
            lock (OpenLock) Open.Remove(this);
            AvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool Exchange(byte[] packet)
    {
        long start = Stopwatch.GetTimestamp();
        _port.Send(packet);
        for (var left = AnswerTimeout; left > TimeSpan.Zero; left = AnswerTimeout - Stopwatch.GetElapsedTime(start))
        {
            if (_port.Receive(left) is not { } reply) break;
            bool answer = KreoPacket.IsAnswer(packet, reply);
            if (answer && reply[7] == 0)
            {
                lock (_lock) _answerMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                return true;
            }
            OddAnswer = Convert.ToHexString(reply.AsSpan(0, Math.Min(reply.Length, 8)));
            if (answer) { Fault = KeyboardFault.Refused; return false; }
        }
        Fault = KeyboardFault.NoAnswer;
        return false;
    }
}
