namespace AuraWave.App;

/// <summary>The app's name and where it saves things.</summary>
internal static class AppId
{
    public const string Name = "AuraWave";

    public static string DataFolder(bool simulated) => simulated
        ? Path.Combine(Path.GetTempPath(), "AuraWave-simulated")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Name);
}
