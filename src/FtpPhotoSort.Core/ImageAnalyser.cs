using System.Numerics;

namespace FtpPhotoSort.Core;

/// <summary>Loads a downscaled greyscale copy of an image. Implemented by each app: Windows Imaging Component on Windows, ImageMagick on Linux.</summary>
public interface IImageLoader
{
    /// <summary>
    /// Decode <paramref name="path"/> to greyscale with its longest side at most <paramref name="maxSide"/> pixels,
    /// with EXIF orientation applied. Returns null if the format cannot be decoded.
    /// </summary>
    GrayImage? LoadGray(string path, int maxSide);
}

/// <summary>Perceptual hashing and simple quality measurements.</summary>
public static class ImageAnalyser
{
    /// <summary>Longest side of the greyscale image the analyser expects.</summary>
    public const int AnalysisSize = 512;

    public static ImageAnalysis Analyse(GrayImage image) => new()
    {
        DHash = DifferenceHash(image),
        Sharpness = LaplacianVariance(image),
        MeanLuma = Mean(image, out var hi, out var lo),
        HighlightClip = hi,
        ShadowClip = lo,
    };

    /// <summary>Number of differing bits between two hashes (uses the CPU's POPCNT instruction where available).</summary>
    public static int HammingDistance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    /// <summary>
    /// 64-bit difference hash: shrink to 9x8, then one bit per horizontally adjacent pair (left brighter than right).
    /// Robust to resizing, compression and small exposure changes; sensitive to composition changes.
    /// </summary>
    public static ulong DifferenceHash(GrayImage image)
    {
        var small = Resize(image, 9, 8);
        ulong hash = 0;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                if (small[y * 9 + x] > small[y * 9 + x + 1])
                    hash |= 1UL << bit;
                bit++;
            }
        }
        return hash;
    }

    /// <summary>Box-filter resize to an exact size, returning averaged values.</summary>
    internal static double[] Resize(GrayImage image, int width, int height)
    {
        var result = new double[width * height];
        double sx = (double)image.Width / width;
        double sy = (double)image.Height / height;
        for (int ty = 0; ty < height; ty++)
        {
            int y0 = (int)(ty * sy), y1 = Math.Max(y0 + 1, (int)Math.Ceiling((ty + 1) * sy));
            y1 = Math.Min(y1, image.Height);
            for (int tx = 0; tx < width; tx++)
            {
                int x0 = (int)(tx * sx), x1 = Math.Max(x0 + 1, (int)Math.Ceiling((tx + 1) * sx));
                x1 = Math.Min(x1, image.Width);
                long sum = 0;
                int count = 0;
                for (int y = y0; y < y1; y++)
                {
                    int row = y * image.Width;
                    for (int x = x0; x < x1; x++)
                    {
                        sum += image.Pixels[row + x];
                        count++;
                    }
                }
                result[ty * width + tx] = count == 0 ? 0 : (double)sum / count;
            }
        }
        return result;
    }

    /// <summary>Variance of the 4-neighbour Laplacian. A standard, cheap focus / motion-blur measure.</summary>
    public static double LaplacianVariance(GrayImage image)
    {
        int w = image.Width, h = image.Height;
        if (w < 3 || h < 3) return 0;
        var px = image.Pixels;
        double sum = 0, sumSq = 0;
        long n = 0;
        for (int y = 1; y < h - 1; y++)
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int i = row + x;
                int lap = px[i - 1] + px[i + 1] + px[i - w] + px[i + w] - 4 * px[i];
                sum += lap;
                sumSq += (double)lap * lap;
                n++;
            }
        }
        var mean = sum / n;
        return sumSq / n - mean * mean;
    }

    private static double Mean(GrayImage image, out double highlightClip, out double shadowClip)
    {
        long sum = 0, hi = 0, lo = 0;
        int n = image.Width * image.Height;
        var px = image.Pixels;
        for (int i = 0; i < n; i++)
        {
            var v = px[i];
            sum += v;
            if (v >= 250) hi++;
            else if (v <= 5) lo++;
        }
        highlightClip = (double)hi / n;
        shadowClip = (double)lo / n;
        return (double)sum / n;
    }
}
