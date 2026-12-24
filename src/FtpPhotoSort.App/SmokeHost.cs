using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FtpPhotoSort.App.Views;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.App;

/// <summary>Lets the shared smoke test drive the WPF window.</summary>
internal sealed class SmokeHost(Window window) : ISmokeHost
{
    public bool CodecsAreOptional => true;

    public async Task Settle(int ms)
    {
        await Task.Delay(ms);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    public void Screenshot(string path)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public byte[] DrawZoomed(LoadedImage photo, ZoomPoint center, int width, int height)
    {
        var pane = new ZoomPane { Source = photo, IsZoomed = true, Center = center };
        pane.Measure(new Size(width, height));
        pane.Arrange(new Rect(0, 0, width, height));
        if (VisualTreeHelper.GetDpi(pane).DpiScaleX != 1) throw new InvalidOperationException("This check expects 100% display scaling");
        var shown = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        shown.Render(pane);
        var pixels = new byte[width * height * 4];
        shown.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    /// <summary>Reports what WPF made of the embedded brand font.</summary>
    public string DescribeBrandFont()
    {
        try
        {
            var brand = (FontFamily)Application.Current.FindResource("BrandFont");
            var parts = new List<string> { $"resource={brand.Source}" };
            foreach (var family in Fonts.GetFontFamilies(new Uri("pack://application:,,,/"), "./Assets/Fonts/"))
                parts.Add($"found='{family.Source}' names={string.Join('/', family.FamilyNames.Values)}");
            foreach (var typeface in brand.GetTypefaces())
                parts.Add($"typeface ok={typeface.TryGetGlyphTypeface(out var g)} file={g?.FontUri}");
            return string.Join("; ", parts);
        }
        catch (Exception ex)
        {
            return "error " + ex.GetType().Name + ": " + ex.Message;
        }
    }
}
