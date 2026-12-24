using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.App.ViewModels;
using FtpPhotoSort.App.Views;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App;

public partial class App : Application
{
    private string? _screenshotDir;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        // FtpPhotoSort.exe --screenshots <photo folder> <output folder> [check photos folder]
        // Loads the folder, saves light/dark screenshots, runs the checks in SmokeChecks and exits. Used by CI as a UI smoke test.
        if (e.Args.Length >= 3 && e.Args[0] == "--screenshots")
        {
            _screenshotDir = Path.GetFullPath(e.Args[2]);
            Directory.CreateDirectory(_screenshotDir);
            ThemeService.Apply(ThemeMode.Light);
            // Marks go to a throwaway file, not the user's own.
            var shotVm = new MainViewModel(new DecisionStore(Path.Combine(Path.GetTempPath(), $"ftp-shots-{Guid.NewGuid():N}.json")));
            var shotWindow = new MainWindow(shotVm) { Width = 1440, Height = 900 };
            MainWindow = shotWindow;
            shotWindow.Show();
            _ = RunScreenshotsAsync(shotWindow, shotVm, Path.GetFullPath(e.Args[1]), _screenshotDir, e.Args.ElementAtOrDefault(3));
            return;
        }

        var vm = new MainViewModel();
        ThemeService.Apply(vm.Settings.Theme);
        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();

        // A folder can be passed on the command line, e.g. from "Open with".
        var folder = e.Args.FirstOrDefault(Directory.Exists);
        if (folder is not null) _ = vm.ScanAsync(folder);
    }

    private async Task RunScreenshotsAsync(Window window, MainViewModel vm, string photos, string output, string? checks)
    {
        try
        {
            await Settle(1000);
            Render(window, Path.Combine(output, "1-welcome-light.png"));

            await vm.ScanAsync(photos);
            if (!vm.HasLibrary || vm.PhotoCount == 0) throw new InvalidOperationException($"No photos loaded from {photos}: {vm.StatusText}");
            await Settle(3000);
            Render(window, Path.Combine(output, "2-groups-light.png"));

            ThemeService.Apply(ThemeMode.Dark);
            await Settle(1500);
            Render(window, Path.Combine(output, "3-groups-dark.png"));

            vm.KeepBestRejectRestCommand.Execute(null);
            vm.IsCompareMode = true;
            await Settle(3000);
            Render(window, Path.Combine(output, "4-compare-dark.png"));

            ThemeService.Apply(ThemeMode.Light);
            await Settle(1500);
            Render(window, Path.Combine(output, "5-compare-light.png"));

            var results = "";
            if (checks is not null)
            {
                results = " checks: " + string.Join("; ",
                    SmokeChecks.Colours(Path.Combine(checks, "colour")),
                    SmokeChecks.Zoom(Path.Combine(checks, "zoom")),
                    await SmokeChecks.MarksAsync(photos, Path.Combine(output, "marks", "decisions.json")));

                // Two 24-megapixel photos side by side at 100%, looking at the same spot.
                vm.IsCompareMode = false;
                await vm.ScanAsync(Path.Combine(checks, "zoom"));
                vm.IsCompareMode = true;
                vm.NextPhotoCommand.Execute(null);
                vm.ZoomCenter = new Point(0.52, 0.5);
                vm.IsZoomed = true;
                await Settle(6000);
                Render(window, Path.Combine(output, "6-zoom-light.png"));
                if (vm.PreviewImage is not { IsFullSize: true } || vm.CompareImage is not { IsFullSize: true } || vm.ZoomText != "100%")
                    throw new InvalidOperationException($"Compare is not at 100%: {vm.ZoomText}");
            }

            File.WriteAllText(Path.Combine(output, "summary.txt"),
                $"photos={vm.PhotoCount} groups={vm.GroupCount} marked={vm.MarkedCount} fonts={DescribeBrandFont()}{results}");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(output, "error.txt"), ex.ToString());
            Shutdown(1);
        }
    }

    /// <summary>Reports what WPF made of the embedded brand font (for the CI smoke test).</summary>
    private static string DescribeBrandFont()
    {
        try
        {
            var brand = (FontFamily)Current.FindResource("BrandFont");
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

    private static async Task Settle(int ms)
    {
        await Task.Delay(ms);
        await Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Render(Window window, string path)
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

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_screenshotDir is not null)
        {
            File.WriteAllText(Path.Combine(_screenshotDir, "error.txt"), e.Exception.ToString());
            Shutdown(1);
            return;
        }
        ConfirmDialog.ShowMessage(MainWindow, "Something went wrong", e.Exception.Message);
    }
}
