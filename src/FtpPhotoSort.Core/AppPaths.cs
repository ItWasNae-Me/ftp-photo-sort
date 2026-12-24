namespace FtpPhotoSort.Core;

public static class AppPaths
{
    /// <summary>%LOCALAPPDATA%\FtpPhotoSort on Windows, ~/.local/share/FtpPhotoSort on Linux.</summary>
    public static string DataFolder => Path.Combine(
        // Without Create this is empty on Linux when ~/.local/share doesn't exist yet.
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "FtpPhotoSort");

    /// <summary>On Linux "a.jpg" and "A.jpg" are two different files; on Windows they are the same one.</summary>
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
