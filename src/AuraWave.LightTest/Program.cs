using System.Runtime.InteropServices;
using AuraWave.Core;
using AuraWave.Windows;

namespace AuraWave.LightTest;

internal static partial class Program
{
    /// <summary>Runs the windows against a fake laptop: no light is touched, and hold lasts 10 seconds.</summary>
    internal static bool Simulated { get; private set; }

    /// <summary>Walk only the edge lamps.</summary>
    internal static bool EdgeOnly { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
        Simulated = args.Contains("--simulate");
        EdgeOnly = args.Contains("--edge");
        string mode = args.FirstOrDefault(a => !a.StartsWith("--"))?.ToLowerInvariant() ?? "menu";
        switch (mode)
        {
            case "list":
                return ListAsync().GetAwaiter().GetResult();
            case "walk" or "hold" or "menu":
                if (mode == "menu") FreeConsole(); // started from the Start menu: no need for a console window
                ApplicationConfiguration.Initialize();
                using (Form? form = mode == "menu" ? new MenuForm() : OpenTest(mode))
                {
                    if (form is null) return 1;
                    Application.Run(form);
                }
                return 0;
            default:
                Console.Error.WriteLine("Usage: AuraWave.LightTest [list | walk | hold] [--edge] [--simulate]");
                return 2;
        }
    }

    /// <summary>Opens the walk or hold window, or explains why it can't and returns null.</summary>
    internal static Form? OpenTest(string mode)
    {
        // Task.Run: waiting on a WinRT call from the window thread would block it.
        ILampDevice? device = Simulated ? new SimulatedLampDevice() : Task.Run(LampArrayDevice.OpenLaptopAsync).GetAwaiter().GetResult();
        if (device is null)
        {
            MessageBox.Show("Windows doesn't report the laptop's lights right now. Check that Settings > Personalization > Dynamic Lighting lists them.", "AuraWave light test");
            return null;
        }
        return mode == "walk" ? new WalkForm(device) : new HoldForm(device);
    }

    /// <summary>Read-only: prints what the devices report and sends no colors.</summary>
    private static async Task<int> ListAsync()
    {
        Console.WriteLine($"Package identity: {PackageName() ?? "none (not registered, or started from the plain exe)"}");
        var devices = await LampArrayDevice.FindAllAsync();
        Console.WriteLine($"Lighting devices: {devices.Count}");
        foreach (var d in devices)
        {
            using (d)
            {
                Console.WriteLine();
                Console.WriteLine($"{d.Name}  [{d.VendorId:X4}:{d.ProductId:X4}]  kind={d.Kind}");
                Console.WriteLine($"MinUpdateInterval: {d.MinUpdateInterval.TotalMilliseconds} ms   IsAvailable: {d.IsAvailable}   Lamps: {d.Lamps.Count}");
                Console.WriteLine("  #    x(mm)    y(mm)    z(mm)  purposes");
                foreach (var l in d.Lamps)
                    Console.WriteLine($" {l.Index,2} {l.Position.X * 1000,8:F1} {l.Position.Y * 1000,8:F1} {l.Position.Z * 1000,8:F1}  {l.Purposes}");
            }
        }
        return devices.Count > 0 ? 0 : 1;
    }

    internal static string? PackageName()
    {
        try { return global::Windows.ApplicationModel.Package.Current.Id.FullName; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Documents\AuraWave: easy to find, and not redirected when the app runs as a package.</summary>
    internal static string ResultPath(string name)
    {
        string dir = Simulated
            ? Path.Combine(Path.GetTempPath(), "AuraWave-simulated")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AuraWave");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();
}
