using System.Numerics;

namespace AuraWave.Core;

/// <summary>
/// Plays looks or music on several devices at the same moment. Each device keeps its own player and safety
/// limiter, because devices differ in lamp count and speed. The first device is the main one.
/// </summary>
public sealed class SyncedPlayer : IDisposable
{
    private readonly ILampDevice[] _devices;
    private readonly EffectPlayer[] _players;
    private readonly MusicVisualizer[] _music;
    private readonly Surface?[] _surfaces;
    private readonly float[][] _heat;
    private readonly bool[] _present;
    private readonly Func<SoundFrame> _sound;
    private readonly TimeProvider _time;
    private SoundFrame _heard;
    private long _last;
    private int _typingVersion;
    private bool _separate;

    public SyncedPlayer(IReadOnlyList<ILampDevice> devices, Profile profile, Func<SoundFrame> sound, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfZero(devices.Count);
        (_sound, _time, _heard) = (sound, time ?? TimeProvider.System, SoundFrame.Silence);
        _devices = [.. devices];
        _players = devices.Select(d => new EffectPlayer(d, profile, _time)).ToArray();
        _music = devices.Select(d => new MusicVisualizer(d.Lamps, () => _heard)).ToArray();
        _surfaces = new Surface?[devices.Count];
        _heat = devices.Select(d => new float[d.Lamps.Count]).ToArray();
        _present = devices.Select(_ => true).ToArray();
        _last = _time.GetTimestamp();
    }

    /// <summary>A device that isn't there keeps its look but plays nothing.</summary>
    public void SetPresent(int device, bool present) => _present[device] = present;

    /// <summary>True if each device plays something of its own.</summary>
    public bool Separate => _separate;

    /// <summary>The device that changes go to while they are separate. Otherwise changes go to all.</summary>
    public int Active { get; private set; }

    public TypingEffect Typing { get; } = new();

    public Profile Profile => _players[Active].Profile;
    public bool PlaysMusic => _players[Active].Music is not null;
    public bool AnyMusic => PlayingMusic.Any();

    /// <summary>The colors the effect asks one device for, before its limiter.</summary>
    public ReadOnlySpan<RgbColor> Requested(int device = 0) => _players[device].Requested;

    public MusicSettings MusicSettings
    {
        get => _music[Active].Settings;
        set { foreach (int i in Chosen) _music[i].Settings = value; }
    }

    /// <summary>The settings of every device that plays music now.</summary>
    public IEnumerable<MusicSettings> PlayingMusic => _players.Where((p, i) => _present[i] && p.Music is not null).Select(p => p.Music!.Settings);

    public Palette? Cover
    {
        get => _music[0].Cover;
        set { foreach (var m in _music) m.Cover = value; }
    }

    public Palette CurrentPalette => _music[Active].CurrentPalette;

    private IEnumerable<int> Chosen => _separate ? [Active] : Enumerable.Range(0, _players.Length);

    /// <summary>Gives each device its place in the picture. Going back from separate looks, all follow the active device.</summary>
    public void Arrange(IReadOnlyList<Surface?> surfaces, bool separate)
    {
        for (int i = 0; i < _players.Length; i++)
        {
            if (_surfaces[i] == surfaces[i]) continue;
            _surfaces[i] = surfaces[i];
            _players[i].Use(surfaces[i]);
            _music[i].Use(surfaces[i]);
        }
        if (_separate && !separate)
        {
            var (profile, music, settings) = (Profile, PlaysMusic, MusicSettings);
            _separate = false;
            MusicSettings = settings;
            Play(profile, crossfade: true);
            if (music) PlayMusic();
        }
        _separate = separate;
        if (!separate) Active = 0;
    }

    public void Choose(int device) => Active = _separate ? device : 0;

    /// <summary>Changes one device for another with the same lamps, such as one with a different speed.</summary>
    public void Replace(int index, ILampDevice device)
    {
        var old = _players[index];
        var player = new EffectPlayer(device, old.Profile, _time);
        player.Use(_surfaces[index]);
        if (old.Music is { } music) player.PlayMusic(music);
        old.Dispose();
        (_players[index], _devices[index]) = (player, device);
    }

    public void Play(Profile profile, bool crossfade)
    {
        foreach (int i in Chosen) _players[i].Play(profile, crossfade);
    }

    public void PlayMusic()
    {
        foreach (int i in Chosen) _players[i].PlayMusic(_music[i]);
    }

    public void StartCrossfade()
    {
        foreach (int i in Chosen) _players[i].StartCrossfade();
    }

    /// <summary>A key went down. Only its place on the keyboard is passed on, and only while a typing effect is on.</summary>
    public void Press(string key)
    {
        if (Typing.Style == TypingStyle.Off) return;
        for (int d = 0; d < _devices.Length; d++)
            if (_present[d] && _devices[d].Lamps.FirstOrDefault(l => l.Key == key) is { } lamp)
            {
                Typing.Add(Place(d, lamp));
                return;
            }
    }

    public void Tick()
    {
        // One clock reading and one sound for all, so the devices can't drift apart.
        long now = _time.GetTimestamp();
        _heard = _sound();
        Typing.Step(Math.Min(_time.GetElapsedTime(_last, now).TotalSeconds, 0.1));
        _last = now;
        if (_typingVersion != Typing.Version)
        {
            _typingVersion = Typing.Version;
            foreach (var h in _heat) Array.Clear(h);
        }
        for (int i = 0; i < _players.Length; i++)
        {
            int d = i;
            if (!_present[d]) continue;
            // Ripples reach the laptop only when both are one picture.
            bool shows = Typing.Style != TypingStyle.Off && (_surfaces[d] is not null || _devices[d].Lamps[0].Key is not null);
            _players[d].Tick(now, shows ? (step, colors) => Typing.Render(Places(d), _devices[d].Lamps[0].Key is not null, _heat[d], step, colors) : null);
        }
    }

    private Vector2[] Places(int device) => _devices[device].Lamps.Select(l => Place(device, l)).ToArray();
    private Vector2 Place(int device, LampInfo lamp) => new Vector2(lamp.Position.X, lamp.Position.Y) + (_surfaces[device]?.Offset ?? Vector2.Zero);

    public void Dispose()
    {
        foreach (var p in _players) p.Dispose();
    }
}
