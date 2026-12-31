using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AuraWave.Windows;

/// <summary>
/// Reports which place on the keyboard goes down, also while another app is in front. For typing effects only, and
/// only while one is on. It reads the position of the key and never what it types, and keeps nothing but which keys
/// are down now, so that a held key counts once.
/// </summary>
public sealed unsafe partial class KeyPlaces : IDisposable
{
    private const uint Input = 0x00FF, Background = 0x100, Remove = 1;

    private readonly nint _window;
    private readonly Action<uint, bool> _pressed;
    private readonly Subclass _proc; // kept so it isn't collected while Windows can call it
    private readonly bool[] _down = new bool[512];

    /// <param name="pressed">Gets the position code of the key, and whether it is one of the keys with an extended code.</param>
    public KeyPlaces(nint window, Action<uint, bool> pressed)
    {
        (_window, _pressed, _proc) = (window, pressed, OnMessage);
        SetWindowSubclass(window, _proc, 7, 0);
        if (!Register(Background, window)) { int error = Marshal.GetLastPInvokeError(); RemoveWindowSubclass(window, _proc, 7); throw new Win32Exception(error); }
    }

    public void Dispose()
    {
        Register(Remove, 0);
        RemoveWindowSubclass(_window, _proc, 7);
    }

    private static bool Register(uint flags, nint window)
    {
        var device = new Device { Page = 1, Usage = 6, Flags = flags, Window = window };
        return RegisterRawInputDevices(&device, 1, sizeof(Device));
    }

    private nint OnMessage(nint window, uint message, nint w, nint l, nuint id, nuint data)
    {
        if (message == Input)
        {
            RawKey key;
            int size = sizeof(RawKey);
            if (GetRawInputData(l, 0x10000003, &key, ref size, sizeof(nint) * 2 + 8) > 0 && key.Type == 1 && key.Code is > 0 and < 256)
            {
                bool extended = (key.Flags & 2) != 0, up = (key.Flags & 1) != 0;
                ref bool down = ref _down[key.Code + (extended ? 256 : 0)];
                if (!up && !down) _pressed(key.Code, extended);
                down = !up;
            }
        }
        return DefSubclassProc(window, message, w, l);
    }

    private delegate nint Subclass(nint window, uint message, nint w, nint l, nuint id, nuint data);
    private struct Device { public ushort Page, Usage; public uint Flags; public nint Window; }

    /// <summary>As Windows lays it out. What the key means and the character are left alone in Rest.</summary>
    private struct RawKey { public uint Type, Size; public nint Source, Extra; public ushort Code, Flags; public fixed byte Rest[20]; }

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RegisterRawInputDevices(Device* devices, uint count, int size);
    [LibraryImport("user32.dll")] private static partial int GetRawInputData(nint input, uint what, void* data, ref int size, int header);
    [LibraryImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowSubclass(nint window, Subclass proc, nuint id, nuint data);
    [LibraryImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RemoveWindowSubclass(nint window, Subclass proc, nuint id);
    [LibraryImport("comctl32.dll")] private static partial nint DefSubclassProc(nint window, uint message, nint w, nint l);
}
