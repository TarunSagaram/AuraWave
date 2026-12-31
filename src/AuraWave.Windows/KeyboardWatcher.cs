using System.Runtime.InteropServices;

namespace AuraWave.Windows;

/// <summary>
/// Knows whether the keyboard is plugged in. Windows says when any such device comes or goes; a slow check besides
/// catches what happened while the laptop slept. It only looks at Windows' list of devices and never opens one.
/// </summary>
public sealed unsafe partial class KeyboardWatcher : IDisposable
{
    private readonly Func<bool> _isConnected;
    private readonly Callback _callback; // kept so it isn't collected while Windows can call it
    private readonly Timer _timer;
    private readonly nint _notifications;
    private int _busy, _again;
    private volatile bool _connected;

    public KeyboardWatcher(Func<bool> isConnected, TimeSpan checkEvery)
    {
        _isConnected = isConnected;
        _connected = isConnected();
        _timer = new Timer(_ => Check(), null, checkEvery, checkEvery);
        _callback = (_, _, _, _, _) => { ThreadPool.QueueUserWorkItem(_ => Check()); return 0; };
        var filter = new Filter { Size = sizeof(Filter), Class = new("4d1e55b2-f16f-11cf-88cb-001111000030") }; // keyboards, mice and the like
        Listening = CM_Register_Notification(&filter, 0, Marshal.GetFunctionPointerForDelegate(_callback), out _notifications) == 0;
    }

    public bool Connected => _connected;

    /// <summary>False if Windows won't tell about changes, so only the slow check is left.</summary>
    public bool Listening { get; }

    private void Check()
    {
        // One check at a time. A change during a check leads to one more, so the last word is never an old one.
        Volatile.Write(ref _again, 1);
        while (Volatile.Read(ref _again) == 1 && Interlocked.Exchange(ref _busy, 1) == 0)
        {
            Volatile.Write(ref _again, 0);
            _connected = _isConnected();
            Volatile.Write(ref _busy, 0);
        }
    }

    public void Dispose()
    {
        if (Listening) CM_Unregister_Notification(_notifications);
        _timer.Dispose();
    }

    private delegate int Callback(nint notification, nint context, int action, nint data, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Filter { public int Size, Flags, Type, Reserved; public Guid Class; public fixed byte Rest[384]; }

    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Register_Notification(Filter* filter, nint context, nint callback, out nint notification);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Unregister_Notification(nint notification);
}
