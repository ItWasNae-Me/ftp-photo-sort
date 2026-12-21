using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App.Services;

/// <summary>
/// Decodes images with Windows Imaging Component. Supports anything Windows has a codec for:
/// JPEG, PNG, TIFF, HEIC (HEIF extension), WebP, and camera RAW (Raw Image Extension).
/// </summary>
public sealed class WicImageLoader : IImageLoader
{
    public GrayImage? LoadGray(string path, int maxSide)
    {
        var bitmap = Load(path, maxSide);
        if (bitmap is null) return null;

        var gray = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
        int w = gray.PixelWidth, h = gray.PixelHeight;
        var pixels = new byte[w * h];
        gray.CopyPixels(pixels, w, 0);
        return new GrayImage(w, h, pixels);
    }

    /// <summary>Decodes at most <paramref name="maxSide"/> pixels on the long edge, upright, frozen (thread-safe).</summary>
    public BitmapSource? Load(string path, int maxSide)
    {
        try
        {
            int width, height, orientation;
            using (var probe = OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                orientation = ReadOrientation(frame);
            }

            using var stream = OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            // Decoding straight to the target size is much faster than decoding full-size then scaling.
            if (Math.Max(width, height) > maxSide)
            {
                if (width >= height) image.DecodePixelWidth = maxSide;
                else image.DecodePixelHeight = maxSide;
            }
            image.EndInit();
            image.Freeze();

            var upright = ApplyOrientation(image, orientation);
            if (!upright.IsFrozen) upright.Freeze();
            return upright;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException
                                       or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException or OverflowException)
        {
            return null;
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
