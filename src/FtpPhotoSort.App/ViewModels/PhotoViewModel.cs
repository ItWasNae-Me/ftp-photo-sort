using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App.ViewModels;

public enum Decision { Undecided, Keep, Reject }

public sealed partial class PhotoViewModel : ObservableObject
{
    public const int ThumbnailSize = 200;
    private static readonly SemaphoreSlim ThumbnailGate = new(Math.Max(2, Environment.ProcessorCount / 2));

    private readonly WicImageLoader _loader;
    private bool _thumbnailRequested;

    public PhotoViewModel(PhotoItem model, WicImageLoader loader)
    {
        Model = model;
        _loader = loader;
    }

    public PhotoItem Model { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeep), nameof(IsReject), nameof(DecisionText))]
    private Decision _decision;

    [ObservableProperty]
    private bool _isBest;

    public bool IsKeep => Decision == Decision.Keep;
    public bool IsReject => Decision == Decision.Reject;
    public string DecisionText => Decision switch { Decision.Keep => "KEEP", Decision.Reject => "REJECT", _ => "" };

    private BitmapSource? _thumbnail;

    /// <summary>Loaded lazily the first time the UI asks for it (only visible items, thanks to virtualisation).</summary>
    public BitmapSource? Thumbnail
    {
        get
        {
            if (!_thumbnailRequested)
            {
                _thumbnailRequested = true;
                _ = LoadThumbnailAsync();
            }
            return _thumbnail;
        }
    }

    private async Task LoadThumbnailAsync()
    {
        await ThumbnailGate.WaitAsync();
        try
        {
            var bmp = await Task.Run(() => _loader.Load(Model.PrimaryPath, ThumbnailSize));
            _thumbnail = bmp;
            OnPropertyChanged(nameof(Thumbnail));
        }
        finally
        {
            ThumbnailGate.Release();
        }
    }

    /// <summary>Frees the thumbnail when its group is no longer on screen.</summary>
    public void ReleaseThumbnail()
    {
        if (_thumbnail is null) return;
        _thumbnail = null;
        _thumbnailRequested = false;
    }

    // ---------- Display text ----------

    public string FileName => Model.FileName;
    public string FolderPath => Path.GetDirectoryName(Model.PrimaryPath) ?? "";

    public string TimeText => Model.HasCaptureTime
        ? Model.SortTime.ToString("ddd d MMM yyyy, HH:mm:ss", CultureInfo.CurrentCulture)
        : Model.SortTime.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture) + " (file date, no EXIF)";

    public string ShortTimeText => Model.SortTime.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    public string CameraText
    {
        get
        {
            var m = Model.Metadata;
            var model = m.CameraModel ?? "";
            if (m.CameraMake is { } make && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase))
                model = $"{make} {model}".Trim();
            return string.IsNullOrWhiteSpace(model) ? "Unknown camera" : model;
        }
    }

    public string? LensText => Model.Metadata.LensModel;

    public string ExposureText
    {
        get
        {
            var m = Model.Metadata;
            var parts = new List<string>();
            if (m.FocalLength is { } fl) parts.Add($"{fl:0.#}mm");
            if (m.FNumber is { } f) parts.Add($"f/{f:0.#}");
            if (m.ExposureTime is { } t) parts.Add(t);
            if (m.Iso is { } iso) parts.Add($"ISO {iso}");
            return parts.Count == 0 ? "—" : string.Join("  ·  ", parts);
        }
    }

    public bool HasLocation => Model.Metadata.Location.HasValue;
    public string LocationText => Model.Metadata.Location?.ToString() ?? "No GPS data";

    public string SizeText
    {
        get
        {
            var m = Model.Metadata;
            var dims = m.Width > 0 ? $"{m.Width} × {m.Height}  ·  " : "";
            return dims + Format.Bytes(Model.TotalBytes);
        }
    }

    public string FilesText => Model.CompanionPaths.Count == 0
        ? Path.GetExtension(Model.PrimaryPath).TrimStart('.').ToUpperInvariant()
        : string.Join(" + ", Model.AllPaths.Select(p => Path.GetExtension(p).TrimStart('.').ToUpperInvariant()));

    public int QualityPercent => (int)Math.Round(Model.QualityScore * 100);

    public string FacesText
    {
        get
        {
            if (Model.Extended is not { } e) return "Not checked";
            if (e.Faces == 0) return "No faces found";
            return $"{e.Faces} face{(e.Faces == 1 ? "" : "s")}, {e.FacesWithOpenEyes} with eyes open";
        }
    }

    public bool CanDecode => Model.Analysis is not null;

    public void RefreshScores()
    {
        OnPropertyChanged(nameof(QualityPercent));
        OnPropertyChanged(nameof(FacesText));
    }
}

internal static class Format
{
    public static string Bytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{v:0.#} {units[u]}";
    }
}
