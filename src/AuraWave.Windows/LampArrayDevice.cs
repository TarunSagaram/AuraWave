using AuraWave.Core;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Color = Windows.UI.Color;

namespace AuraWave.Windows;

/// <summary>A Windows Dynamic Lighting device. Uses only the LampArray API and never writes saved settings.</summary>
public sealed class LampArrayDevice : ILampDevice
{
    public const ushort AsusVendorId = 0x0B05;
    public const ushort G615ProductId = 0x19B6;

    private LampArray? _array;
    private readonly int[] _indices;

    private LampArray Array => _array ?? throw new ObjectDisposedException(nameof(LampArrayDevice));

    private LampArrayDevice(string name, LampArray array)
    {
        _array = array;
        Name = name;
        _indices = Enumerable.Range(0, array.LampCount).ToArray();
        Lamps = _indices.Select(i =>
        {
            var info = array.GetLampInfo(i);
            return new Core.LampInfo(i, info.Position, info.Purposes.ToString());
        }).ToArray();
        array.AvailabilityChanged += OnAvailabilityChanged;
    }

    public string Name { get; }
    public IReadOnlyList<Core.LampInfo> Lamps { get; }
    public TimeSpan MinUpdateInterval => Array.MinUpdateInterval;
    public bool IsAvailable => _array is { IsConnected: true, IsAvailable: true };
    public ushort VendorId => Array.HardwareVendorId;
    public ushort ProductId => Array.HardwareProductId;
    public string Kind => Array.LampArrayKind.ToString();
    public event EventHandler? AvailabilityChanged;

    public static async Task<IReadOnlyList<LampArrayDevice>> FindAllAsync()
    {
        var found = new List<LampArrayDevice>();
        foreach (var info in await DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector()))
            if (await LampArray.FromIdAsync(info.Id) is { } array)
                found.Add(new LampArrayDevice(info.Name, array));
        return found;
    }

    /// <summary>Opens the laptop's own lights, or returns null if they are not there. Other RGB devices are left alone.</summary>
    public static async Task<LampArrayDevice?> OpenLaptopAsync()
    {
        LampArrayDevice? laptop = null;
        foreach (var device in await FindAllAsync())
        {
            if (laptop is null && device.VendorId == AsusVendorId && device.ProductId == G615ProductId) laptop = device;
            else device.Dispose();
        }
        return laptop;
    }

    public void Apply(SafeFrame frame)
    {
        var colors = new Color[_indices.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            var c = frame.Colors[i];
            colors[i] = Color.FromArgb(255, c.R, c.G, c.B);
        }
        Array.SetColorsForIndices(colors, _indices);
    }

    private void OnAvailabilityChanged(LampArray sender, object args) => AvailabilityChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// LampArray has no close call. Windows takes the lights back once nothing in this process holds the
    /// object, so let go of it now instead of whenever the garbage collector next runs.
    /// </summary>
    public void Dispose()
    {
        if (_array is null) return;
        Release();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void Release()
    {
        _array!.AvailabilityChanged -= OnAvailabilityChanged;
        _array = null;
    }
}
