using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FtpPhotoSort.Linux.Services;
using FtpPhotoSort.Linux.Views;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux;

/// <summary>Lets the shared smoke test drive the Avalonia window.</summary>
internal sealed class SmokeHost(Window window) : ISmokeHost
{
    public bool CodecsAreOptional => false;

    public async Task Settle(int ms)
    {
        await Task.Delay(ms);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    public void Screenshot(string path)
    {
        window.UpdateLayout();
        var content = (Control)window.Content!;
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(content.Bounds.Width), (int)Math.Ceiling(content.Bounds.Height)));
        bitmap.Render(content);
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }

    public byte[] DrawZoomed(LoadedImage photo, ZoomPoint center, int width, int height)
    {
        var pane = new ZoomPane { Source = photo, IsZoomed = true, Center = center };
        pane.Measure(new Size(width, height));
        pane.Arrange(new Rect(0, 0, width, height));
        using var shown = new RenderTargetBitmap(new PixelSize(width, height));
        shown.Render(pane);
        return MagickPhotoLoader.CopyPixels(shown, 0, 0, width, height);
    }

    /// <summary>Reports whether the embedded brand font was found, rather than quietly replaced.</summary>
    public string DescribeBrandFont()
    {
        Application.Current!.TryGetResource("BrandFont", null, out var resource);
        var family = (FontFamily)resource!;
        if (!FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var glyphs) || glyphs.FamilyName != "Sixtyfour")
            throw new InvalidOperationException("The Sixtyfour font did not load");
        return glyphs.FamilyName;
    }
}
