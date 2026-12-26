namespace FrameWise.Core;

public static class Paths
{
    public static string Data { get; } = Create(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrameWise"));
    public static string Backups { get; } = Create(Path.Combine(Data, "backups"));
    public static string UserProfile { get; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Local { get; } = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Roaming { get; } = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string Documents { get; } = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static string Redact(string text) =>
        text.Replace(UserProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase)
            .Replace(UserProfile.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);

    private static string Create(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}
