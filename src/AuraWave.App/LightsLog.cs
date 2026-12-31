namespace AuraWave.App;

/// <summary>
/// A plain-text record of when Windows gave or took the lights and when a keyboard was lit, in the app's Documents folder.
/// It never names other apps. Logging problems are ignored: they must not disturb the lights.
/// </summary>
internal sealed class LightsLog(bool fake)
{
    private const long MaxBytes = 1_000_000;
    private readonly Lock _lock = new();

    private readonly string _path = Path.Combine(
        AppId.DataFolder(fake),
        "lights-log.txt");

    public void Write(string text)
    {
        lock (_lock)
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes) File.Move(_path, Path.ChangeExtension(_path, ".old.txt"), overwrite: true);
            File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {text}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
