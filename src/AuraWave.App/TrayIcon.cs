using System.Runtime.InteropServices;

namespace AuraWave.App;

/// <summary>The icon next to the clock, with its menu. WinUI has none of its own, so this uses the Windows shell directly.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint TrayMessage = 0x8001, Command = 0x0111, LeftUp = 0x0202, RightUp = 0x0205;
    private const int ShowId = 1, LightsOffId = 2, QuitId = 3, MusicId = 4, KeyboardOffId = 5;

    private readonly nint _window, _icon;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Func<bool> _lightsOn, _musicOn;
    private readonly SubclassProc _proc; // kept so it isn't collected while Windows can call it
    private string _tip = AppId.Name;

    public TrayIcon(nint window, string iconFile, Func<bool> lightsOn, Func<bool> musicOn)
    {
        (_window, _lightsOn, _musicOn, _proc) = (window, lightsOn, musicOn, OnMessage);
        _icon = LoadImage(0, iconFile, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        SetWindowSubclass(window, _proc, 1, 0);
        Add();
    }

    public event Action? ShowWindow, LightsOff, KeyboardOff, ToggleMusic, Quit;

    /// <summary>Whether the real keyboard is lit, so the menu offers to turn it off.</summary>
    public bool KeyboardOn { get; set; }

    public void SetTip(string text)
    {
        _tip = text.Length > 127 ? text[..127] : text;
        var data = Data();
        ShellNotifyIcon(1, ref data);
    }

    public void Dispose()
    {
        var data = Data();
        ShellNotifyIcon(2, ref data);
        RemoveWindowSubclass(_window, _proc, 1);
        DestroyIcon(_icon);
    }

    private void Add()
    {
        var data = Data();
        ShellNotifyIcon(0, ref data);
    }

    private NotifyIconData Data() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = _window, Id = 1, Flags = 1 | 2 | 4, Message = TrayMessage,
        Icon = _icon, Tip = _tip, Info = "", InfoTitle = "",
    };

    private nint OnMessage(nint window, uint message, nint w, nint l, nuint id, nuint data)
    {
        if (message == _taskbarCreated) Add(); // Explorer restarted
        else if (message == TrayMessage && (uint)l == LeftUp) ShowWindow?.Invoke();
        else if (message == TrayMessage && (uint)l == RightUp) ShowMenu();
        else if (message == Command && (w >> 16) == 0 && l == 0) Run((int)w & 0xFFFF);
        return DefSubclassProc(window, message, w, l);
    }

    private void ShowMenu()
    {
        nint menu = CreatePopupMenu();
        AppendMenu(menu, 0, ShowId, "Show " + AppId.Name);
        AppendMenu(menu, _musicOn() ? 8u : 0u, MusicId, "Music Vibe"); // 8: with a check mark
        AppendMenu(menu, _lightsOn() ? 0u : 1u, LightsOffId, "Turn off \"Control my lights\"");
        if (KeyboardOn) AppendMenu(menu, 0, KeyboardOffId, "Turn off \"Light my keyboard\"");
        AppendMenu(menu, 0x800, 0, null);
        AppendMenu(menu, 0, QuitId, "Quit");
        GetCursorPos(out var at);
        SetForegroundWindow(_window); // without this the menu stays open when you click elsewhere
        Run(TrackPopupMenuEx(menu, 0x100 | 0x20, at.X, at.Y, _window, 0));
        DestroyMenu(menu);
    }

    private void Run(int id)
    {
        if (id == ShowId) ShowWindow?.Invoke();
        else if (id == LightsOffId) LightsOff?.Invoke();
        else if (id == KeyboardOffId) KeyboardOff?.Invoke();
        else if (id == MusicId) ToggleMusic?.Invoke();
        else if (id == QuitId) Quit?.Invoke();
    }

    private delegate nint SubclassProc(nint window, uint message, nint w, nint l, nuint id, nuint data);

    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] private static extern bool ShellNotifyIcon(uint action, ref NotifyIconData data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint window, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point at);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}
