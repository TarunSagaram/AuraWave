using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuraWave.Core;

public enum TestStage { FirstKey, KeyWalk, OtherLights, SpeedCheck, Finished, Stopped }

/// <summary>One speed of the speed check. Times are how long the keyboard took to answer, in milliseconds.</summary>
public sealed record SpeedResult(int Wanted, double Reached, int Answers, double UsualMs, double SlowestMs, bool Clean);

public sealed record KeyboardTestResult
{
    public string Keyboard { get; init; } = "Kreo Hive RGB (320F:5055)";
    public DateTime Date { get; init; }
    public TestStage Stage { get; init; }
    public string? FirstKey { get; init; }
    /// <summary>Which light sits under which key: the key's place on the board, never what was typed.</summary>
    public IReadOnlyDictionary<int, string> Keys { get; init; } = new Dictionary<int, string>();
    public IReadOnlyList<int> NotLit { get; init; } = [];
    /// <summary>Lights that were called "Not in the picture".</summary>
    public IReadOnlyList<int> NotKeys { get; init; } = [];
    public IReadOnlyList<SpeedResult> Speeds { get; init; } = [];
    public string Problem { get; init; } = "None";
    public string? OddAnswer { get; init; }
    public bool LightsHandedBack { get; init; }
    /// <summary>The first key lit up as expected, the test ran to its end, and at least one speed was steady.</summary>
    public bool Passed { get; init; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    /// <summary>This result with lights that were found later. They replace what was known about the same lights and keys.</summary>
    public KeyboardTestResult With(IReadOnlyDictionary<int, string> found, DateTime date) => this with
    {
        Date = date,
        Keys = Keys.Where(k => !found.ContainsKey(k.Key) && !found.Values.Contains(k.Value)).Concat(found).ToDictionary(k => k.Key, k => k.Value),
        NotLit = [.. NotLit.Where(s => !found.ContainsKey(s))], NotKeys = [.. NotKeys.Where(s => !found.ContainsKey(s))],
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null if the text isn't a test result.</summary>
    public static KeyboardTestResult? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<KeyboardTestResult>(json, Json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// The guided test: one dim key, then key by key, then speed. All light is dim and goes through a
/// <see cref="LightingSession"/> and its limiter. Not thread-safe; call it from one thread.
/// </summary>
public sealed class KeyboardTest : IDisposable
{
    /// <summary>A quarter of full brightness.</summary>
    public static readonly RgbColor Dim = new(0, 64, 64);
    public static readonly IReadOnlyList<int> Speeds = [5, 8, 10, 12, 15, 20, 25, 30];
    public const int EscSlot = 0;
    /// <summary>After moving on, key presses are ignored until the next key has had time to light up.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(350), SpeedTime = TimeSpan.FromSeconds(5);

    /// <summary>Where a Hive 75 has its lights: eight numbers per column of keys, one per row. Found in a first walk, except which of 114 and 115 is Insert and which is End. They are taken to run from front to back, as Page Up and Page Down do.</summary>
    public static IReadOnlyDictionary<string, int> ExpectedSlots { get; } = Expect();

    private readonly KreoKeyboard _keyboard;
    private readonly LightingSession _lights;
    private readonly TimeProvider _time;
    private readonly SortedDictionary<int, string> _keys = [];
    private readonly SortedSet<int> _notLit = [], _unknown = [];
    private readonly List<SpeedResult> _speeds = [];
    private readonly Stack<int> _done = new();
    private List<int> _order;
    private int _at;
    private long _since;
    private string? _firstKey, _repeated;
    private readonly bool _short;

    /// <param name="only">Just these keys, one after the other, instead of the whole test. For a map that is already known but for them.</param>
    public KeyboardTest(KeyboardPort port, TimeProvider? time = null, IReadOnlyList<string>? only = null)
    {
        _time = time ?? TimeProvider.System;
        _keyboard = new KreoKeyboard(port);
        _lights = new LightingSession(_keyboard, time: _time);
        // Row by row, so the light moves like reading.
        _order = [.. KeyboardLayout.Compact75.Keys.Select(k => ExpectedSlots.GetValueOrDefault(k.Name, -1)).Where(s => s >= 0)];
        if (only is not null) (_short, _order, Stage) = (true, [.. only.Select(k => ExpectedSlots[k])], TestStage.KeyWalk);
        _since = _time.GetTimestamp();
    }

    public TestStage Stage { get; private set; }
    public KeyboardFault Problem => _keyboard.Fault;
    public IReadOnlyDictionary<int, string> Keys => _keys;
    public (int Done, int All) Progress => Stage == TestStage.SpeedCheck ? (_speeds.Count, Speeds.Count) : (_at, _order.Count);
    public int SpeedNow => Speeds[Math.Min(_speeds.Count, Speeds.Count - 1)];
    public int BestSpeed => _speeds.Where(s => s.Clean).Select(s => s.Wanted).DefaultIfEmpty(0).Max();
    /// <summary>The key that should be lit now, if the starting map is right.</summary>
    public string? ExpectedKey => Stage switch
    {
        TestStage.FirstKey => "Esc",
        TestStage.KeyWalk => ExpectedSlots.FirstOrDefault(e => e.Value == _order[_at]).Key,
        _ => null,
    };
    public bool Running => Stage is not (TestStage.Finished or TestStage.Stopped);
    private bool Settled => _time.GetElapsedTime(_since) >= SettleTime;

    public KeyboardTestResult Result => new()
    {
        Date = _time.GetLocalNow().DateTime, Stage = Stage, FirstKey = _firstKey, Keys = new Dictionary<int, string>(_keys), NotLit = [.. _notLit], NotKeys = [.. _unknown],
        Speeds = [.. _speeds], Problem = _keyboard.Fault.ToString(), OddAnswer = _keyboard.OddAnswer, LightsHandedBack = _keyboard.HandedBack,
        Passed = Stage == TestStage.Finished && BestSpeed > 0 && _firstKey == "It lit",
    };

    /// <summary>Call often. Returns true when the stage changed by itself.</summary>
    public bool Tick()
    {
        if (!Running) return false;
        if (!_keyboard.IsAvailable) { Stage = TestStage.Stopped; return true; }
        var before = Stage;
        if (Stage == TestStage.SpeedCheck) CheckSpeed();
        for (int slot = 0; slot < KreoPacket.Slots; slot++) _lights.SetTarget(slot, Wanted(slot));
        if (Running) _lights.Tick();
        return Stage != before;
    }

    private RgbColor Wanted(int slot) => Stage switch
    {
        TestStage.FirstKey => slot == EscSlot ? Dim : RgbColor.Black,
        TestStage.KeyWalk => slot == _order[_at] ? Dim : RgbColor.Black,
        TestStage.OtherLights => Untried.Contains(slot) ? Dim : RgbColor.Black,
        // A slow wave from left to right that takes four seconds.
        TestStage.SpeedCheck => new(0, (byte)(40 + 24 * Math.Sin(Math.Tau * (_time.GetElapsedTime(0).TotalSeconds % 4 / 4 - slot / 8 / 16.0))), 64),
        _ => RgbColor.Black,
    };

    private HashSet<int> Untried => [.. Enumerable.Range(0, KreoPacket.Slots).Where(s => !_keys.ContainsKey(s) && !_notLit.Contains(s) && !_unknown.Contains(s))];

    /// <summary>What happened with the first key. Anything but <paramref name="lit"/> ends the test.</summary>
    public void AnswerFirstKey(bool lit, string words)
    {
        if (Stage != TestStage.FirstKey) return;
        _firstKey = words;
        if (lit) Go(TestStage.KeyWalk); else Stop();
    }

    /// <summary>The key under the light was pressed. Returns false if it was ignored: too early, or already used once.</summary>
    public bool Press(string key)
    {
        if (Stage != TestStage.KeyWalk || !Settled) return false;
        // Some keys have two lights, so a second press of the same key is taken as meant.
        if (_keys.ContainsValue(key) && _repeated != key) { _repeated = key; return false; }
        _keys[_order[_at]] = key;
        Next();
        return true;
    }

    public void NothingLit()
    {
        if (Stage != TestStage.KeyWalk || !Settled) return;
        _notLit.Add(_order[_at]);
        Next();
    }

    /// <summary>A light with a key that can't be pressed here or named.</summary>
    public void Skip()
    {
        if (Stage != TestStage.KeyWalk || !Settled) return;
        _unknown.Add(_order[_at]);
        Next();
    }

    public void Back()
    {
        if (Stage != TestStage.KeyWalk || _done.Count == 0) return;
        _done.Pop();
        int slot = _order[--_at];
        _keys.Remove(slot);
        _notLit.Remove(slot);
        _unknown.Remove(slot);
        Go(TestStage.KeyWalk);
    }

    /// <summary>After the walk every number that hasn't been tried is lit together, to see if a key was missed.</summary>
    public void AnswerOtherLights(bool anyLit)
    {
        if (Stage != TestStage.OtherLights || !Settled) return;
        if (!anyLit) { Go(TestStage.SpeedCheck); return; }
        (_order, _at) = ([.. Untried.Order()], 0);
        _done.Clear();
        Go(TestStage.KeyWalk);
    }

    public void SkipToSpeedCheck()
    {
        if (Stage is TestStage.KeyWalk or TestStage.OtherLights) Go(TestStage.SpeedCheck);
    }

    /// <summary>Hands the lights back now.</summary>
    public void Stop()
    {
        if (Running) Stage = TestStage.Stopped;
        _keyboard.Dispose();
    }

    public void Dispose()
    {
        Stop();
        _lights.Dispose();
    }

    private static Dictionary<string, int> Expect()
    {
        var slots = new Dictionary<string, int>();
        foreach (var row in KeyboardLayout.Compact75.Keys.GroupBy(k => (int)k.Y))
        {
            int[] numbers = row.Key switch
            {
                1 => [.. Enumerable.Range(0, 14).Select(i => i * 8 + 1), 115],
                2 => [.. Enumerable.Range(0, 14).Select(i => i * 8 + 2), 114],
                3 => [3, 11, 19, 27, 35, 43, 51, 59, 67, 75, 83, 91, 107, 123],
                4 => [4, 20, 28, 36, 44, 52, 60, 68, 76, 84, 92, 108, 116, 122],
                5 => [5, 13, 21, 45, 77, 85, 101, 109, 117, 125],
                _ => [.. Enumerable.Range(0, 14).Select(i => i * 8 + row.Key)],
            };
            foreach (var (key, number) in row.Zip(numbers)) slots[key.Name] = number;
        }
        return slots;
    }

    private void Next()
    {
        _done.Push(_order[_at++]);
        if (_at < _order.Count) Go(TestStage.KeyWalk);
        else if (_short) { Stage = TestStage.Finished; _keyboard.Dispose(); }
        else Go(Untried.Count > 0 ? TestStage.OtherLights : TestStage.SpeedCheck);
    }

    private void Go(TestStage stage)
    {
        (Stage, _since, _repeated) = (stage, _time.GetTimestamp(), null);
        if (stage != TestStage.SpeedCheck) return;
        _keyboard.Interval = TimeSpan.FromSeconds(1.0 / Speeds[0]);
        _keyboard.Repeat = true;
        _keyboard.TakeStats();
    }

    private void CheckSpeed()
    {
        var spent = _time.GetElapsedTime(_since);
        if (spent < SpeedTime) return;
        int wanted = SpeedNow;
        var (frames, ms) = _keyboard.TakeStats();
        double reached = frames / spent.TotalSeconds;
        Array.Sort(ms);
        bool clean = reached >= wanted * 0.9;
        _speeds.Add(new(wanted, Math.Round(reached, 1), ms.Length, ms.Length == 0 ? 0 : Math.Round(ms[ms.Length / 2], 2), ms.Length == 0 ? 0 : Math.Round(ms[^1], 2), clean));
        if (!clean || _speeds.Count == Speeds.Count)
        {
            Stage = TestStage.Finished;
            _keyboard.Dispose();
            return;
        }
        _keyboard.Interval = TimeSpan.FromSeconds(1.0 / SpeedNow);
        _since = _time.GetTimestamp();
    }
}
