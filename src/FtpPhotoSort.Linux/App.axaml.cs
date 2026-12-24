using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using FtpPhotoSort.Linux.Services;
using FtpPhotoSort.Linux.Views;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux;

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime _desktop = null!;
    private string? _screenshotDir;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        _desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;

        var args = desktop.Args ?? [];
        var platform = new LinuxPlatform();

        // Used by CI: see SmokeTest.
        if (args.Length >= 3 && args[0] == "--screenshots")
        {
            _screenshotDir = Path.GetFullPath(args[2]);
            Directory.CreateDirectory(_screenshotDir);
            var shotVm = SmokeTest.CreateViewModel(platform);
            shotVm.ApplyTheme(ThemeMode.Light);
            var shotWindow = new MainWindow(shotVm) { Width = 1440, Height = 900 };
            desktop.MainWindow = shotWindow;
            shotWindow.Opened += async (_, _) =>
                desktop.Shutdown(await new SmokeTest(platform, new SmokeHost(shotWindow), shotVm)
                    .RunAsync(Path.GetFullPath(args[1]), _screenshotDir, args.ElementAtOrDefault(3)));
            return;
        }

        var vm = new MainViewModel(platform);
        vm.ApplyTheme(vm.Settings.Theme);
        desktop.MainWindow = new MainWindow(vm);

        // A folder can be passed on the command line, e.g. from "Open with".
        var folder = args.FirstOrDefault(Directory.Exists);
        if (folder is not null) desktop.MainWindow.Opened += (_, _) => _ = vm.ScanAsync(Path.GetFullPath(folder));
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_screenshotDir is not null)
        {
            File.WriteAllText(Path.Combine(_screenshotDir, "error.txt"), e.Exception.ToString());
            _desktop.Shutdown(1);
            return;
        }
        ConfirmDialog.ShowMessage(_desktop.MainWindow, "Something went wrong", e.Exception.Message);
    }
}
