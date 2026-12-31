using System.ComponentModel;
using System.Runtime.InteropServices;
using AuraWave.Core;
using Microsoft.Win32.SafeHandles;

namespace AuraWave.Windows;

/// <summary>
/// Finds and opens the lighting channel of a Kreo Hive RGB, and nothing else: USB ID 320F:5055, usage page FF1C, usage 92,
/// 64-byte messages, and the keyboard's own name.
/// </summary>
public static partial class KreoFinder
{
    private const ushort Vendor = 0x320F, Product = 0x5055, UsagePage = 0xFF1C, Usage = 0x92;

    /// <summary>
    /// Whether it is plugged in, from Windows' list of devices alone: nothing is opened and the keyboard isn't asked anything.
    /// Other brands use the same USB ID, so the name Windows noted when it was plugged in must match too.
    /// </summary>
    public static unsafe bool IsConnected()
    {
        const int Present = 0x100, Enumerator = 1;
        if (CM_Get_Device_ID_List_Size(out int length, "HID", Enumerator | Present) != 0) return false;
        var list = new char[length + 1024]; // room for one that arrives in between
        if (CM_Get_Device_ID_List("HID", list, list.Length, Enumerator | Present) != 0) return false;
        foreach (string id in new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!id.Contains($"VID_{Vendor:X4}&PID_{Product:X4}", StringComparison.OrdinalIgnoreCase)) continue;
            if (CM_Locate_DevNode(out uint node, id, 0) != 0) continue;
            if (!Text(node, HardwareIds).Contains($"HID_DEVICE_UP:{UsagePage:X4}_U:{Usage:X4}", StringComparison.OrdinalIgnoreCase)) continue;
            // The name belongs to the USB device above it.
            for (int i = 0; i < 3 && CM_Get_Parent(out node, node, 0) == 0; i++)
                if (Text(node, NameFromDevice).Contains("Kreo Hive", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static readonly PropertyKey HardwareIds = new() { Group = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 3 };
    private static readonly PropertyKey NameFromDevice = new() { Group = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Id = 4 };

    private static unsafe string Text(uint node, PropertyKey key)
    {
        char* text = stackalloc char[1024];
        int bytes = 2048;
        return CM_Get_DevNode_Property(node, in key, out _, text, ref bytes, 0) == 0 ? new string(text, 0, bytes / 2) : "";
    }

    /// <summary>Opens the keyboard, or returns null if it isn't there or something else has it.</summary>
    public static KeyboardPort? Open()
    {
        if (FindPath() is not { } path) return null;
        // Not shared: two programs lighting it at once would mix their colors past the flash limit. If another has it, this fails.
        var handle = CreateFile(path, 0xC0000000, 0, 0, 3, 0x40000000, 0); // read and write, overlapped
        if (handle.IsInvalid || !IsRightChannel(handle)) { handle.Dispose(); return null; }
        return new StreamPort(new FileStream(handle, FileAccess.ReadWrite, 0, isAsync: true));
    }

    private static string? FindPath()
    {
        HidD_GetHidGuid(out var hid);
        nint list = SetupDiGetClassDevs(in hid, null, 0, 0x12); // present devices with an interface
        if (list == -1) return null;
        try
        {
            var item = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(list, 0, in hid, i, ref item); i++)
            {
                SetupDiGetDeviceInterfaceDetail(list, in item, 0, 0, out int size, 0);
                nint detail = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(detail, 8);
                    if (!SetupDiGetDeviceInterfaceDetail(list, in item, detail, size, out _, 0)) continue;
                    string path = Marshal.PtrToStringUni(detail + 4) ?? "";
                    if (!path.Contains($"vid_{Vendor:x4}&pid_{Product:x4}", StringComparison.OrdinalIgnoreCase)) continue;
                    using var handle = CreateFile(path, 0, 3, 0, 3, 0, 0); // no read or write access: only to ask what it is
                    if (!handle.IsInvalid && IsRightChannel(handle)) return path;
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(list); }
        return null;
    }

    private static unsafe bool IsRightChannel(SafeFileHandle handle)
    {
        var id = new Attributes { Size = sizeof(Attributes) };
        if (!HidD_GetAttributes(handle, ref id) || id.Vendor != Vendor || id.Product != Product) return false;
        char* name = stackalloc char[128];
        if (!HidD_GetProductString(handle, name, 254) || !new string(name).Contains("Kreo Hive", StringComparison.OrdinalIgnoreCase)) return false;
        if (!HidD_GetPreparsedData(handle, out nint data)) return false;
        ushort* caps = stackalloc ushort[32]; // usage, usage page, then the input, output and feature sizes
        int ok = HidP_GetCaps(data, caps);
        HidD_FreePreparsedData(data);
        return ok == 0x00110000 && caps[0] == Usage && caps[1] == UsagePage && caps[2] == KreoPacket.Size && caps[3] == KreoPacket.Size;
    }

    private struct PropertyKey { public Guid Group; public int Id; }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_ID_List_Size(out int length, string filter, int flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_ID_List(string filter, [Out] char[] list, int length, int flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Locate_DevNode(out uint node, string id, int flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Parent(out uint parent, uint node, int flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")] private static unsafe partial int CM_Get_DevNode_Property(uint node, in PropertyKey key, out int type, void* value, ref int bytes, int flags);

    private struct InterfaceData { public int Size; public Guid Class; public int Flags; public nint Reserved; }
    private struct Attributes { public int Size; public ushort Vendor, Product, Version; }

    [LibraryImport("hid.dll")] private static partial void HidD_GetHidGuid(out Guid guid);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static unsafe partial bool HidD_GetProductString(SafeFileHandle device, char* text, int bytes);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_GetPreparsedData(SafeFileHandle device, out nint data);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_FreePreparsedData(nint data);
    [LibraryImport("hid.dll")] private static unsafe partial int HidP_GetCaps(nint data, ushort* caps);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint SetupDiGetClassDevs(in Guid type, string? filter, nint window, int flags);
    [LibraryImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiEnumDeviceInterfaces(nint list, nint device, in Guid type, int index, ref InterfaceData item);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiGetDeviceInterfaceDetail(nint list, in InterfaceData item, nint detail, int size, out int needed, nint device);
    [LibraryImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiDestroyDeviceInfoList(nint list);
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)] private static partial SafeFileHandle CreateFile(string path, uint access, int share, nint security, int create, int flags, nint template);
}

/// <summary>Calls back just before the laptop sleeps, when Windows waits for the call to finish, and after it woke up.</summary>
public sealed partial class SleepWatcher : IDisposable
{
    private readonly Callback _callback; // kept so it isn't collected while Windows can call it
    private readonly nint _handle;

    public SleepWatcher(Action beforeSleep, Action? afterWake = null)
    {
        _callback = (_, type, _) => { if (type == 4) beforeSleep(); else if (type is 7 or 18) afterWake?.Invoke(); return 0; };
        var to = new Subscription { Call = Marshal.GetFunctionPointerForDelegate(_callback) };
        int error = PowerRegisterSuspendResumeNotification(2, in to, out _handle);
        if (error != 0) throw new Win32Exception(error);
    }

    public void Dispose() => PowerUnregisterSuspendResumeNotification(_handle);

    private delegate int Callback(nint context, int type, nint setting);
    private struct Subscription { public nint Call, Context; }
    [LibraryImport("powrprof.dll")] private static partial int PowerRegisterSuspendResumeNotification(int flags, in Subscription to, out nint handle);
    [LibraryImport("powrprof.dll")] private static partial int PowerUnregisterSuspendResumeNotification(nint handle);
}

/// <summary>Makes short waits exact while it exists, for measuring speed.</summary>
public sealed partial class ExactTiming : IDisposable
{
    public ExactTiming() => _ = timeBeginPeriod(1);
    public void Dispose() => _ = timeEndPeriod(1);
    [LibraryImport("winmm.dll")] private static partial int timeBeginPeriod(int ms);
    [LibraryImport("winmm.dll")] private static partial int timeEndPeriod(int ms);
}
