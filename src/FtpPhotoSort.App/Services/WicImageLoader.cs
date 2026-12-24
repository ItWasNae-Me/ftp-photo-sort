using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App.Services;

/// <summary>A decoded photo, possibly smaller than the original, with the original's upright size.</summary>
public sealed record LoadedImage(BitmapSource Bitmap, int FullWidth, int FullHeight)
{
    public bool IsFullSize => Bitmap.PixelWidth >= FullWidth && Bitmap.PixelHeight >= FullHeight;
}

/// <summary>
/// Decodes images with Windows Imaging Component. Supports anything Windows has a codec for:
/// JPEG, PNG, TIFF, HEIC (HEIF extension), WebP, and camera RAW (Raw Image Extension).
/// </summary>
public sealed class WicImageLoader : IImageLoader
{
    public GrayImage? LoadGray(string path, int maxSide)
    {
        // Brightness only, so skip the colour conversion.
        var bitmap = Load(path, maxSide, matchColours: false)?.Bitmap;
        if (bitmap is null) return null;

        var gray = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
        int w = gray.PixelWidth, h = gray.PixelHeight;
        var pixels = new byte[w * h];
        gray.CopyPixels(pixels, w, 0);
        return new GrayImage(w, h, pixels);
    }

    /// <summary>
    /// Decodes at most <paramref name="maxSide"/> pixels on the long edge (every pixel by default), upright, frozen
    /// (thread-safe), and converted from the photo's own colour profile to sRGB for the screen.
    /// </summary>
    public LoadedImage? Load(string path, int maxSide = int.MaxValue, bool matchColours = true)
    {
        try
        {
            int width, height, orientation;
            ColorContext? profile = null;
            using (var probe = OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                orientation = ReadOrientation(frame);
                if (matchColours) profile = ReadRgbProfile(frame);
            }

            using var stream = OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            // WPF's own profile handling decodes full-size and ignores DecodePixelWidth, so colours are matched afterwards.
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            // Decoding straight to the target size is much faster than decoding full-size then scaling.
            if (Math.Max(width, height) > maxSide)
            {
                if (width >= height) image.DecodePixelWidth = maxSide;
                else image.DecodePixelHeight = maxSide;
            }
            image.EndInit();
            image.Freeze();

            var result = matchColours ? MatchColours(image, path, profile) : image;
            var upright = ApplyOrientation(result, orientation);
            // Do the rotation now, on this thread, rather than while drawing.
            if (!ReferenceEquals(upright, result)) upright = new CachedBitmap(upright, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (!upright.IsFrozen) upright.Freeze();
            return orientation >= 5 ? new LoadedImage(upright, height, width) : new LoadedImage(upright, width, height);
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            return null;
        }
    }

    private static bool IsDecodeError(Exception ex) =>
        ex is IOException or NotSupportedException or FileFormatException
            or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or OverflowException or OutOfMemoryException;

    private static BitmapSource MatchColours(BitmapSource image, string path, ColorContext? profile)
    {
        try
        {
            if (ColourProfiles.IsUntaggedAdobeRgb(path))
            {
                var bgr = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
                int w = bgr.PixelWidth, h = bgr.PixelHeight;
                var pixels = new byte[w * h * 4];
                bgr.CopyPixels(pixels, w * 4, 0);
                ColourProfiles.AdobeRgbToSrgb(pixels, w, h);
                var converted = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
                converted.Freeze();
                return converted;
            }
            if (profile is not null)
            {
                var srgb = new ColorContext(PixelFormats.Bgra32);
                var converted = new ColorConvertedBitmap(image, profile, srgb, PixelFormats.Pbgra32);
                var cached = new CachedBitmap(converted, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                cached.Freeze();
                return cached;
            }
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            // A damaged profile: showing the photo unconverted beats not showing it.
        }
        return image;
    }

    /// <summary>The embedded profile, if it is one that can be applied to decoded RGB pixels.</summary>
    private static ColorContext? ReadRgbProfile(BitmapFrame frame)
    {
        try
        {
            if (frame.ColorContexts?.FirstOrDefault() is not { } context) return null;
            using var stream = context.OpenProfileStream();
            var header = new byte[128];
            return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
                   && ColourProfiles.IsRgbProfile(header) ? context : null;
        }
        catch (Exception ex) when (IsDecodeError(ex) || ex is NullReferenceException)
        {
            return null; // WPF can throw on malformed profiles
        }
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    private static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation"))
            {
                var value = md.GetQuery("System.Photo.Orientation");
                if (value is ushort u) return u;
                if (value is int i) return i;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
        }
        return 1;
    }

    /// <summary>Applies an EXIF orientation (1..8) so the image displays upright.</summary>
    internal static BitmapSource ApplyOrientation(BitmapSource source, int orientation)
    {
        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270),
            _ => null,
        };
        return transform is null ? source : new TransformedBitmap(source, transform);
    }
}
