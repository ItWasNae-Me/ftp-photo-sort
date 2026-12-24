using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using FtpPhotoSort.Shared;
using Microsoft.VisualBasic.FileIO;

namespace FtpPhotoSort.App.Services;

public sealed class WindowsPlatform : IAppPlatform
{
    public IPhotoLoader Loader { get; } = new WicImageLoader();

    public string TrashName => "Recycle Bin";

    public void MoveToTrash(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);

    public void ShowInFileManager(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });

    public void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public bool IsDark => ThemeService.IsDark;
    public void ApplyTheme(ThemeMode mode) => ThemeService.Apply(mode);

    public void RunWhenIdle(Action action) => Application.Current.Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
}
