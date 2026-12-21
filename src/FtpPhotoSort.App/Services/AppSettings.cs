using System.IO;
using System.Text.Json;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App.Services;

public enum ThemeMode { System, Light, Dark }

public enum DeleteMode { RecycleBin, MoveToRejectedFolder }

/// <summary>User preferences, stored in %LOCALAPPDATA%\FtpPhotoSort\settings.json.</summary>
public sealed class AppSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public DeleteMode DeleteMode { get; set; } = DeleteMode.RecycleBin;

    /// <summary>1 = only near-duplicates, 10 = anything with similar framing.</summary>
    public int Sensitivity { get; set; } = 6;
    public int BurstSeconds { get; set; } = 2;
    public int MaxGapMinutes { get; set; } = 10;
    public bool Recursive { get; set; } = true;
    public bool HideSingles { get; set; } = true;

    public bool UsePython { get; set; }
    public string? PythonPath { get; set; }

    public string? LastFolder { get; set; }

    public GroupingOptions ToGroupingOptions() => GroupingOptions.FromSensitivity(Sensitivity, BurstSeconds, MaxGapMinutes);

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FtpPhotoSort", "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
