using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.App.ViewModels;
using FtpPhotoSort.App.Views;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App;

/// <summary>Checks that need real Windows imaging, run by CI on the photos from tools/make_check_photos.py. Each throws on failure.</summary>
internal static class SmokeChecks
{
    // The same patches as PATCHES in tools/make_check_photos.py.
    private static readonly (int R, int G, int B)[] Patches = { (200, 60, 50), (60, 180, 70), (40, 80, 200) };

    /// <summary>Every file shows the same three colours once its colour space is taken into account, at any decode size.</summary>
    public static string Colours(string folder)
    {
        var loader = new WicImageLoader();
        var files = Directory.GetFiles(folder);
        Require(files.Length >= 5, $"expected the colour samples in {folder}");
        int worst = 0;
        foreach (var file in files)
        foreach (var maxSide in new[] { int.MaxValue, 300 })
        {
            var image = loader.Load(file, maxSide);
            Require(image is not null, $"{file} did not load");
            Require(Math.Max(image!.Bitmap.PixelWidth, image.Bitmap.PixelHeight) == Math.Min(900, maxSide), $"{file} decoded at the wrong size");
            for (int i = 0; i < Patches.Length; i++)
            {
                int w = image.Bitmap.PixelWidth;
                var px = Pixels(image.Bitmap, new Int32Rect(w * (2 * i + 1) / 6, image.Bitmap.PixelHeight / 2, 1, 1));
                var (r, g, b) = Patches[i];
                int off = new[] { Math.Abs(px[2] - r), Math.Abs(px[1] - g), Math.Abs(px[0] - b) }.Max();
                worst = Math.Max(worst, off);
                Require(off <= 5, $"{Path.GetFileName(file)} at {w}px, patch {i}: expected {r},{g},{b} but got {px[2]},{px[1]},{px[0]}");
            }
        }
        return $"colours ok, {files.Length} files, off by at most {worst}";
    }

    /// <summary>At 100% the pane shows the photo's own pixels, one for one.</summary>
    public static string Zoom(string folder)
    {
        var loader = new WicImageLoader();
        var sideways = loader.Load(Path.Combine(folder, "sideways.jpg"), 2560);
        Require(sideways is { FullWidth: 4000, FullHeight: 6000, IsFullSize: false }, "sideways preview has the wrong size");

        var full = loader.Load(Path.Combine(folder, "IMG_0001.jpg"))!;
        Require(full is { FullWidth: 6000, FullHeight: 4000, IsFullSize: true }, "full-size photo was scaled down");

        const int w = 400, h = 300;
        var pane = new ZoomPane { Source = full, IsZoomed = true, Center = new Point(0.5, 0.5) };
        pane.Measure(new Size(w, h));
        pane.Arrange(new Rect(0, 0, w, h));
        var dpi = VisualTreeHelper.GetDpi(pane);
        Require(dpi.DpiScaleX == 1, "this check expects 100% display scaling");
        var shown = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        shown.Render(pane);

        var actual = Pixels(shown, new Int32Rect(0, 0, w, h));
        var expected = Pixels(full.Bitmap, new Int32Rect(3000 - w / 2, 2000 - h / 2, w, h));
        int worst = 0;
        for (int i = 0; i < actual.Length; i++)
            if (i % 4 != 3) worst = Math.Max(worst, Math.Abs(actual[i] - expected[i]));
        Require(worst <= 1, $"100% zoom differs from the photo by up to {worst}");
        return "100% zoom is pixel for pixel";
    }

    /// <summary>Marks come back in a new session, and Undo takes back a whole group.</summary>
    public static async Task<string> MarksAsync(string photos, string storeFile)
    {
        var first = new MainViewModel(new DecisionStore(storeFile));
        await first.ScanAsync(photos);
        var group = first.SelectedGroup!;
        first.KeepBestRejectRestCommand.Execute(null);
        int marked = first.MarkedCount;
        Require(marked == group.Count - 1 && marked > 0, $"expected {group.Count - 1} marked but got {marked}");
        first.KeepBestRejectRestCommand.Execute(null);
        Require(first.MarkedCount > marked, "the second group was not marked");
        first.UndoCommand.Execute(null);
        Require(first.MarkedCount == marked, "Undo did not take back exactly one group");
        first.OnClosing();

        var second = new MainViewModel(new DecisionStore(storeFile));
        await second.ScanAsync(photos);
        Require(second.MarkedCount == marked, $"{marked} marked before closing but {second.MarkedCount} after reopening");
        Require(second.StatusText.StartsWith("RESTORED", StringComparison.Ordinal), $"unexpected status {second.StatusText}");
        Require(second.SelectedGroup is { IsReviewed: false }, "did not carry on from the first undecided group");
        return $"marks ok, {marked} restored";
    }

    private static byte[] Pixels(BitmapSource source, Int32Rect area)
    {
        var bgra = new FormatConvertedBitmap(new CroppedBitmap(source, area), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[area.Width * area.Height * 4];
        bgra.CopyPixels(pixels, area.Width * 4, 0);
        return pixels;
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
