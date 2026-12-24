using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

public static class PythonHelper
{
    /// <summary>The optional helper, shipped next to the app.</summary>
    public static string ScriptPath => Path.Combine(AppContext.BaseDirectory, "python", "ftp_analyse.py");

    /// <summary>For the Test button in Settings.</summary>
    public static async Task<string> TestAsync(string? pythonPath)
    {
        var (analyser, message) = await PythonAnalyser.CreateAsync(ScriptPath, string.IsNullOrWhiteSpace(pythonPath) ? null : pythonPath.Trim());
        return analyser is null ? "Not ready: " + message : $"Ready ({analyser.Description}): {message}";
    }
}
