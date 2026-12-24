using System.IO;
using System.Windows;
using System.Windows.Threading;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.App.Views;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.App;

public partial class App : Application
{
    private string? _screenshotDir;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        var platform = new WindowsPlatform();

        // Used by CI: see SmokeTest.
        if (e.Args.Length >= 3 && e.Args[0] == "--screenshots")
        {
            _screenshotDir = Path.GetFullPath(e.Args[2]);
            Directory.CreateDirectory(_screenshotDir);
            var shotVm = SmokeTest.CreateViewModel(platform);
            shotVm.ApplyTheme(ThemeMode.Light);
            var shotWindow = new MainWindow(shotVm) { Width = 1440, Height = 900 };
            MainWindow = shotWindow;
            shotWindow.Show();
            _ = RunSmokeTestAsync(new SmokeTest(platform, new SmokeHost(shotWindow), shotVm), e.Args);
            return;
        }

        var vm = new MainViewModel(platform);
        vm.ApplyTheme(vm.Settings.Theme);
        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();

        // A folder can be passed on the command line, e.g. from "Open with".
        var folder = e.Args.FirstOrDefault(Directory.Exists);
        if (folder is not null) _ = vm.ScanAsync(folder);
    }

    private async Task RunSmokeTestAsync(SmokeTest test, string[] args) =>
        Shutdown(await test.RunAsync(Path.GetFullPath(args[1]), _screenshotDir!, args.ElementAtOrDefault(3)));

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
