using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Icc;

namespace FtpPhotoSort.Core;

/// <summary>Works out which colour space a photo is in, and converts Adobe RGB to sRGB.</summary>
public static class ColourProfiles
{
    private const double AdobeGamma = 563.0 / 256.0;
    private const int EncodeSteps = 4095;
    private static readonly float[] AdobeToLinear = Enumerable.Range(0, 256).Select(v => (float)Math.Pow(v / 255.0, AdobeGamma)).ToArray();
    private static readonly byte[] LinearToSrgb = Enumerable.Range(0, EncodeSteps + 1).Select(i => EncodeSrgb(i / (double)EncodeSteps)).ToArray();

    /// <summary>
    /// True for a JPEG that is Adobe RGB but only says so in EXIF ("R03"), with no profile embedded.
    /// Many cameras do this, and Windows treats such files as sRGB, which makes them look dull.
    /// </summary>
    public static bool IsUntaggedAdobeRgb(string path)
    {
        var ext = Path.GetExtension(path);
        if (!ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            && !ext.Equals(".jpe", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var dirs = ImageMetadataReader.ReadMetadata(path);
            return !dirs.OfType<IccDirectory>().Any()
                   && dirs.OfType<ExifInteropDirectory>().Any(d =>
                       d.GetString(ExifDirectoryBase.TagInteropIndex)?.Trim('\0', ' ').Equals("R03", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>True if an ICC profile describes RGB data (rather than CMYK or greyscale).</summary>
    public static bool IsRgbProfile(ReadOnlySpan<byte> icc) => icc.Length >= 128 && icc.Slice(16, 4).SequenceEqual("RGB "u8);

    /// <summary>Converts 32-bit BGRx pixels from Adobe RGB (1998) to sRGB in place.</summary>
    public static void AdobeRgbToSrgb(byte[] bgrx, int width, int height)
    {
        Parallel.For(0, height, y =>
        {
            var row = bgrx.AsSpan(y * width * 4, width * 4);
            for (int i = 0; i < row.Length; i += 4)
            {
                float b = AdobeToLinear[row[i]], g = AdobeToLinear[row[i + 1]], r = AdobeToLinear[row[i + 2]];
                // Both spaces share a white point and green/blue chromaticities are close, so most terms are zero.
                row[i] = Encode(-0.04294f * g + 1.04294f * b);
                row[i + 1] = Encode(g);
                row[i + 2] = Encode(1.39836f * r - 0.39836f * g);
            }
        });
    }

    private static byte Encode(float linear) => LinearToSrgb[(int)(Math.Clamp(linear, 0f, 1f) * EncodeSteps + 0.5f)];

    private static byte EncodeSrgb(double v) =>
        (byte)Math.Round(255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055));
}
