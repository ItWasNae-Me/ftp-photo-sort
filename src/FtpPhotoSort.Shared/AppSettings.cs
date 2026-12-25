using System.Text.Json;
using System.Text.Json.Serialization;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

public enum ThemeMode { System, Light, Dark }

public enum DeleteMode { RecycleBin, MoveToRejectedFolder }

/// <summary>User preferences, stored in settings.json in <see cref="AppPaths.DataFolder"/>.</summary>
public sealed class AppSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public DeleteMode DeleteMode { get; set; } = DeleteMode.RecycleBin;

    /// <summary>1 = only near-duplicates, 10 = anything with similar framing.</summary>
    public int Sensitivity { get; set; } = 6;
    public int BurstSeconds { get; set; } = 2;
    public int MaxGapMinutes { get; set; } = 10;
    public bool Recursive { get; set; } = true;

    /// <summary>
    /// Off by default, or most of an ordinary folder looks as if it wasn't found. It used to be on and was saved as "HideSingles"
    /// whether or not the user had chosen it, so it is stored under a new name to leave that value behind.
    /// </summary>
    [JsonPropertyName("HideSinglePhotos")]
    public bool HideSingles { get; set; }

    public bool UsePython { get; set; }
    public string? PythonPath { get; set; }

    public string? LastFolder { get; set; }

    public GroupingOptions ToGroupingOptions() => GroupingOptions.FromSensitivity(Sensitivity, BurstSeconds, MaxGapMinutes);

    private static string FilePath => Path.Combine(AppPaths.DataFolder, "settings.json");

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
