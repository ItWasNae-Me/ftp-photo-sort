using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MdDirectory = MetadataExtractor.Directory;

namespace FtpPhotoSort.Core;

/// <summary>Reads capture time, GPS and camera details from EXIF.</summary>
public static class MetadataReader
{
    private const int TagSubSecTimeOriginal = 0x9291;

    public static PhotoMetadata Read(PhotoItem photo)
    {
        // Prefer EXIF from the displayable file, then fall back to the RAW companion.
        foreach (var path in photo.AllPaths.Where(FileScanner.IsImage))
        {
            var md = TryRead(path);
            if (md is not null && (md.CaptureTime.HasValue || md.Location.HasValue))
                return md;
        }
        return TryRead(photo.PrimaryPath) ?? new PhotoMetadata();
    }

    public static PhotoMetadata? TryRead(string path)
    {
        IReadOnlyList<MdDirectory> dirs;
        try
        {
            dirs = ImageMetadataReader.ReadMetadata(path);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
        return FromDirectories(dirs);
    }

    internal static PhotoMetadata FromDirectories(IReadOnlyList<MdDirectory> dirs)
    {
        var subIfd = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
        var gps = dirs.OfType<GpsDirectory>().FirstOrDefault();

        DateTime? capture = null;
        if (subIfd is not null)
        {
            if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dto)) capture = dto;
            else if (subIfd.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out var dtd)) capture = dtd;

            // Sub-second precision keeps burst frames in order.
            if (capture.HasValue)
            {
                var sub = subIfd.GetString(TagSubSecTimeOriginal);
                if (!string.IsNullOrWhiteSpace(sub) && int.TryParse(sub.Trim(), out var subValue) && subValue > 0)
                {
                    var digits = sub.Trim().Length;
                    capture = capture.Value.AddTicks((long)(subValue * TimeSpan.TicksPerSecond / Math.Pow(10, digits)));
                }
            }
        }
        if (capture is null && ifd0 is not null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var dt))
            capture = dt;

        GeoPoint? location = null;
        if (gps?.GetGeoLocation() is { IsZero: false } geo)
            location = new GeoPoint(geo.Latitude, geo.Longitude);

        int width = 0, height = 0;
        if (subIfd is not null)
        {
            subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out width);
            subIfd.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out height);
        }
        if (width == 0 || height == 0)
        {
            var jpeg = dirs.OfType<JpegDirectory>().FirstOrDefault();
            if (jpeg is not null)
            {
                jpeg.TryGetInt32(JpegDirectory.TagImageWidth, out width);
                jpeg.TryGetInt32(JpegDirectory.TagImageHeight, out height);
            }
            var png = dirs.OfType<PngDirectory>().FirstOrDefault();
            if (png is not null)
            {
                png.TryGetInt32(PngDirectory.TagImageWidth, out width);
                png.TryGetInt32(PngDirectory.TagImageHeight, out height);
            }
        }

        int orientation = 1;
        ifd0?.TryGetInt32(ExifDirectoryBase.TagOrientation, out orientation);
        if (orientation is < 1 or > 8) orientation = 1;

        double? fNumber = null, focal = null;
        int? iso = null;
        if (subIfd is not null)
        {
            // TryGetDouble reads both rational (cameras) and floating point (some editors) values.
            if (subIfd.TryGetDouble(ExifDirectoryBase.TagFNumber, out var f) && f > 0 && double.IsFinite(f)) fNumber = f;
            if (subIfd.TryGetDouble(ExifDirectoryBase.TagFocalLength, out var fl) && fl > 0 && double.IsFinite(fl)) focal = fl;
            if (subIfd.TryGetInt32(ExifDirectoryBase.TagIsoEquivalent, out var isoValue)) iso = isoValue;
        }

        return new PhotoMetadata
        {
            CaptureTime = capture,
            Location = location,
            CameraMake = Clean(ifd0?.GetDescription(ExifDirectoryBase.TagMake)),
            CameraModel = Clean(ifd0?.GetDescription(ExifDirectoryBase.TagModel)),
            LensModel = Clean(subIfd?.GetDescription(ExifDirectoryBase.TagLensModel)),
            ExposureTime = Clean(subIfd?.GetDescription(ExifDirectoryBase.TagExposureTime)),
            FNumber = fNumber,
            Iso = iso,
            FocalLength = focal,
            Width = width,
            Height = height,
            Orientation = orientation,
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().TrimEnd('\0');
}
