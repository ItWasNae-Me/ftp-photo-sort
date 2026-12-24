using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FtpPhotoSort.Core;
using FtpPhotoSort.Shared;
using ImageMagick;
using ImageMagick.Formats;

namespace FtpPhotoSort.Linux.Services;

/// <summary>
/// Decodes images with ImageMagick, which ships with the app: JPEG, PNG, TIFF, HEIC, AVIF, WebP, GIF, BMP and camera RAW,
/// with nothing to install. The Windows app uses the codecs built into Windows for the same job.
/// </summary>
public sealed class MagickPhotoLoader : IPhotoLoader
{
    private const int BytesPerPixel = 4;

    /// <summary>A RAW file's built-in JPEG counts as full size if it is at least this much of the sensor's size (cameras trim the edges).</summary>
    private const double NearlyFullSize = 0.97;

    static MagickPhotoLoader()
    {
        // The app already decodes several photos at once.
        ResourceLimits.Thread = 1;
    }

    public GrayImage? LoadGray(string path, int maxSide)
    {
        // Brightness only, so skip the colour conversion.
        if (Decode(path, maxSide, matchColours: false) is not { } photo) return null;
        var gray = new byte[photo.Width * photo.Height];
        for (int i = 0; i < gray.Length; i++)
        {
            var p = photo.Bgra.AsSpan(i * BytesPerPixel, 3);
            gray[i] = (byte)((p[0] * 114 + p[1] * 587 + p[2] * 299 + 500) / 1000);
        }
        return new GrayImage(photo.Width, photo.Height, gray);
    }

    public LoadedImage? Load(string path, int maxSide = int.MaxValue)
    {
        if (Decode(path, maxSide, matchColours: true) is not { } photo) return null;
        return new LoadedImage(ToBitmap(photo), photo.Width, photo.Height, photo.FullWidth, photo.FullHeight);
    }

    public byte[] ReadPixels(LoadedImage image, int x, int y, int width, int height) => CopyPixels((Bitmap)image.Bitmap, x, y, width, height);

    internal static byte[] CopyPixels(Bitmap bitmap, int x, int y, int width, int height)
    {
        var pixels = new byte[width * height * BytesPerPixel];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(x, y, width, height), pin.AddrOfPinnedObject(), pixels.Length, width * BytesPerPixel);
        }
        finally
        {
            pin.Free();
        }
        return pixels;
    }

    private sealed record Decoded(byte[] Bgra, int Width, int Height, int FullWidth, int FullHeight);

    private static Decoded? Decode(string path, int maxSide, bool matchColours)
    {
        try
        {
            bool raw = FileScanner.RawExtensions.Contains(Path.GetExtension(path));
            using var image = raw ? ReadRaw(path, maxSide) : Read(path, maxSide);
            if (image is null) return null;

            int width = (int)Math.Max(image.BaseWidth, image.Width), height = (int)Math.Max(image.BaseHeight, image.Height);
            if (image.Width < image.Height != width < height && image.Width != image.Height) (width, height) = (height, width);
            if (image.Orientation is Orientation.LeftTop or Orientation.RightTop or Orientation.RightBottom or Orientation.LeftBottom)
                (width, height) = (height, width);

            if (Math.Max(image.Width, image.Height) > maxSide)
            {
                image.FilterType = FilterType.Triangle;
                image.Resize((uint)maxSide, (uint)maxSide);
            }
            image.AutoOrient();

            bool adobe = matchColours && ColourProfiles.IsUntaggedAdobeRgb(path);
            ToSrgb(image, matchColours && !adobe);

            using var pixels = image.GetPixelsUnsafe();
            var bgra = pixels.ToByteArray(PixelMapping.BGRA)!;
            if (adobe) ColourProfiles.AdobeRgbToSrgb(bgra, (int)image.Width, (int)image.Height);
            return new Decoded(bgra, (int)image.Width, (int)image.Height, width, height);
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static MagickImage? Read(string path, int maxSide)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        var header = new byte[16];
        int read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        if (Sniff(header.AsSpan(0, read)) is not { } format) return null;
        stream.Position = 0;
        return new MagickImage(stream, Settings(format, maxSide));
    }

    /// <summary>
    /// The file's real type, from its first bytes. ImageMagick can also run scripts and fetch other files through some formats,
    /// so a file only gets as far as its decoder if it is one of these.
    /// </summary>
    private static MagickFormat? Sniff(ReadOnlySpan<byte> h) => h switch
    {
        [0xFF, 0xD8, 0xFF, ..] => MagickFormat.Jpeg,
        [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => MagickFormat.Png,
        [(byte)'I', (byte)'I', 0x2A or 0x2B, 0, ..] or [(byte)'M', (byte)'M', 0, 0x2A or 0x2B, ..] => MagickFormat.Tiff,
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => MagickFormat.WebP,
        [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', ..] => MagickFormat.Avif,
        [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', ..] => MagickFormat.Heic,
        [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => MagickFormat.Gif,
        [(byte)'B', (byte)'M', ..] => MagickFormat.Bmp,
        _ => null,
    };

    private static MagickReadSettings Settings(MagickFormat format, int maxSide)
    {
        var settings = new MagickReadSettings { Format = format, FrameIndex = 0, FrameCount = 1 };
        // Decoding a JPEG straight to about the right size is much faster than decoding it full-size, then scaling.
        if (format == MagickFormat.Jpeg && maxSide < int.MaxValue)
            settings.SetDefines(new JpegReadDefines { Size = new MagickGeometry((uint)maxSide, (uint)maxSide) });
        return settings;
    }

    /// <summary>
    /// Nearly every RAW file carries a JPEG made by the camera. Using it is many times faster than developing the RAW and has
    /// the camera's own colours, so the RAW is only developed when that JPEG is missing or too small.
    /// </summary>
    private static MagickImage? ReadRaw(string path, int maxSide)
    {
        var full = new MagickImageInfo();
        full.Read(path, new MagickReadSettings { Format = MagickFormat.Dng });
        double wanted = Math.Min(maxSide, Math.Max(full.Width, full.Height) * NearlyFullSize);

        if (ReadBuiltInJpeg(path, maxSide) is { } preview)
        {
            if (Math.Max(preview.BaseWidth, preview.BaseHeight) >= wanted) return preview;
            preview.Dispose();
        }
        return new MagickImage(path, new MagickReadSettings { Format = MagickFormat.Dng });
    }

    private static MagickImage? ReadBuiltInJpeg(string path, int maxSide)
    {
        using var raw = new MagickImage();
        var settings = new MagickReadSettings { Format = MagickFormat.Dng };
        settings.SetDefines(new DngReadDefines { ReadThumbnail = true });
        raw.Ping(path, settings);
        if (raw.GetProfile("dng:thumbnail")?.ToByteArray() is not { } bytes || Sniff(bytes) != MagickFormat.Jpeg) return null;
        var jpeg = new MagickImage(bytes, Settings(MagickFormat.Jpeg, maxSide));
        // Some cameras leave the orientation out of the built-in JPEG.
        if (jpeg.Orientation == Orientation.Undefined) jpeg.Orientation = raw.Orientation;
        return jpeg;
    }

    private static void ToSrgb(MagickImage image, bool useProfile)
    {
        try
        {
            if (useProfile && image.GetColorProfile() is { } profile
                           && (image.ColorSpace == ColorSpace.CMYK || ColourProfiles.IsRgbProfile(profile.ToByteArray())))
            {
                image.TransformColorSpace(ColorProfiles.SRGB);
                return;
            }
        }
        catch (MagickException)
        {
            // A damaged profile: showing the photo unconverted beats not showing it.
        }
        if (image.ColorSpace != ColorSpace.sRGB) image.ColorSpace = ColorSpace.sRGB;
    }

    private static Bitmap ToBitmap(Decoded photo)
    {
        var pin = GCHandle.Alloc(photo.Bgra, GCHandleType.Pinned);
        try
        {
            var bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, pin.AddrOfPinnedObject(),
                new PixelSize(photo.Width, photo.Height), new Vector(96, 96), photo.Width * BytesPerPixel);
            Weights.Add(bitmap, new NativeWeight(photo.Bgra.Length));
            return bitmap;
        }
        finally
        {
            pin.Free();
        }
    }

    private static readonly ConditionalWeakTable<Bitmap, NativeWeight> Weights = new();

    /// <summary>
    /// Bitmap pixels live outside .NET's memory. Telling the garbage collector how big they are makes it free unused photos
    /// promptly; otherwise browsing at 100% would keep piling up hundreds of megabytes.
    /// </summary>
    private sealed class NativeWeight
    {
        private readonly long _bytes;

        public NativeWeight(long bytes)
        {
            _bytes = bytes;
            GC.AddMemoryPressure(bytes);
        }

        ~NativeWeight() => GC.RemoveMemoryPressure(_bytes);
    }
}
