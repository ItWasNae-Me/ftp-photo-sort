namespace FtpPhotoSort.Core;

/// <summary>A latitude / longitude pair in decimal degrees.</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    private const double EarthRadiusMetres = 6_371_000;

    /// <summary>Great-circle distance in metres (haversine).</summary>
    public double DistanceTo(GeoPoint other)
    {
        static double Rad(double d) => d * Math.PI / 180.0;
        var dLat = Rad(other.Latitude - Latitude);
        var dLon = Rad(other.Longitude - Longitude);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(Latitude)) * Math.Cos(Rad(other.Latitude)) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusMetres * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    public override string ToString() => $"{Latitude:0.00000}, {Longitude:0.00000}";
}

/// <summary>An 8-bit greyscale image, used for hashing and quality scoring.</summary>
public sealed class GrayImage
{
    public GrayImage(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (pixels.Length < width * height) throw new ArgumentException("Pixel buffer too small.", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public byte this[int x, int y] => Pixels[y * Width + x];
}

/// <summary>Metadata read from the file (EXIF / file system).</summary>
public sealed record PhotoMetadata
{
    public DateTime? CaptureTime { get; init; }
    public GeoPoint? Location { get; init; }
    public string? CameraMake { get; init; }
    public string? CameraModel { get; init; }
    public string? LensModel { get; init; }
    public string? ExposureTime { get; init; }
    public double? FNumber { get; init; }
    public int? Iso { get; init; }
    public double? FocalLength { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>EXIF orientation 1..8 (1 = upright).</summary>
    public int Orientation { get; init; } = 1;
}

/// <summary>Pixel-derived measurements used for grouping and choosing the best shot.</summary>
public sealed record ImageAnalysis
{
    /// <summary>64-bit difference hash (dHash) of the image.</summary>
    public ulong DHash { get; init; }
    /// <summary>Variance of the Laplacian; higher means sharper.</summary>
    public double Sharpness { get; init; }
    /// <summary>Mean brightness 0..255.</summary>
    public double MeanLuma { get; init; }
    /// <summary>Fraction of pixels that are blown highlights (&gt;= 250).</summary>
    public double HighlightClip { get; init; }
    /// <summary>Fraction of pixels that are crushed shadows (&lt;= 5).</summary>
    public double ShadowClip { get; init; }
}

/// <summary>Optional extra analysis supplied by the Python helper (OpenCV).</summary>
public sealed record ExtendedAnalysis
{
    public int Faces { get; init; }
    /// <summary>Faces where at least one open eye was detected.</summary>
    public int FacesWithOpenEyes { get; init; }
    /// <summary>Sharpness measured inside detected faces (variance of Laplacian), if any.</summary>
    public double? FaceSharpness { get; init; }
    /// <summary>High-resolution sharpness from the helper.</summary>
    public double? Sharpness { get; init; }
}

/// <summary>
/// One photograph. A photo may consist of several files that share a base name
/// (for example IMG_0001.JPG + IMG_0001.CR3 + IMG_0001.xmp); they are kept and deleted together.
/// </summary>
public sealed class PhotoItem
{
    public PhotoItem(string primaryPath, IReadOnlyList<string> companionPaths, long totalBytes, DateTime fileTime)
    {
        PrimaryPath = primaryPath;
        CompanionPaths = companionPaths;
        TotalBytes = totalBytes;
        FileTime = fileTime;
    }

    /// <summary>The file used for display and analysis (a JPEG/PNG/HEIC if available, otherwise the RAW).</summary>
    public string PrimaryPath { get; }
    /// <summary>Other files belonging to the same shot (RAW, sidecars).</summary>
    public IReadOnlyList<string> CompanionPaths { get; }
    public IEnumerable<string> AllPaths => CompanionPaths.Prepend(PrimaryPath);
    public string FileName => Path.GetFileName(PrimaryPath);
    public long TotalBytes { get; }
    public DateTime FileTime { get; }

    public PhotoMetadata Metadata { get; set; } = new();
    public ImageAnalysis? Analysis { get; set; }
    public ExtendedAnalysis? Extended { get; set; }

    /// <summary>Quality score relative to the other photos in its group (0..1).</summary>
    public double QualityScore { get; set; }

    public bool HasCaptureTime => Metadata.CaptureTime.HasValue;
    public DateTime SortTime => Metadata.CaptureTime ?? FileTime;

    public override string ToString() => FileName;
}

/// <summary>Photos that look like the same moment: candidates for keeping one and deleting the rest.</summary>
public sealed class PhotoGroup
{
    public PhotoGroup(int id, IReadOnlyList<PhotoItem> photos)
    {
        Id = id;
        Photos = photos;
    }

    public int Id { get; }
    public IReadOnlyList<PhotoItem> Photos { get; }
    public DateTime Start => Photos.Min(p => p.SortTime);
    public DateTime End => Photos.Max(p => p.SortTime);
    public GeoPoint? Location => Photos.Select(p => p.Metadata.Location).FirstOrDefault(l => l.HasValue);
    /// <summary>The photo suggested as the keeper.</summary>
    public PhotoItem? Best { get; set; }
}

/// <summary>A run of groups taken at roughly the same time and place (an outing / shoot).</summary>
public sealed class PhotoEvent
{
    public PhotoEvent(int id, IReadOnlyList<PhotoGroup> groups)
    {
        Id = id;
        Groups = groups;
    }

    public int Id { get; }
    public IReadOnlyList<PhotoGroup> Groups { get; }
    public DateTime Start => Groups.Min(g => g.Start);
    public DateTime End => Groups.Max(g => g.End);
    public GeoPoint? Location => Groups.Select(g => g.Location).FirstOrDefault(l => l.HasValue);
    public int PhotoCount => Groups.Sum(g => g.Photos.Count);
}

public sealed record ScanProgress(string Stage, int Done, int Total);
