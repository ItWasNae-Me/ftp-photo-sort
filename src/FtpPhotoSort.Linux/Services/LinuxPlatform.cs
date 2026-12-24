using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using FtpPhotoSort.Core;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux.Services;

public sealed class LinuxPlatform : IAppPlatform
{
    private static readonly Lazy<Bitmap> LightLogo = new(() => Asset("SimplifiedLogo_Light.png"));
    private static readonly Lazy<Bitmap> DarkLogo = new(() => Asset("SimplifiedLogo_Dark.png"));

    private readonly FreedesktopTrash _trash = new();

    public IPhotoLoader Loader { get; } = new MagickPhotoLoader();

    public string TrashName => "Trash";

    public void MoveToTrash(string path) => _trash.Move(path);

    public void ShowInFileManager(string path)
    {
        // The standard way to ask any file manager to select a file. Older ones lack it, so fall back to opening the folder.
        var call = Start("dbus-send", "--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "/org/freedesktop/FileManager1",
            "org.freedesktop.FileManager1.ShowItems", $"array:string:{new Uri("file://" + EscapePath(path)).AbsoluteUri.Replace(",", "%2C")}", "string:");
        _ = Task.Run(() =>
        {
            if (call is not null && call.WaitForExit(5000) && call.ExitCode == 0) return;
            if (Path.GetDirectoryName(path) is { } folder) Start("xdg-open", folder);
        });
    }

    public void OpenUrl(string url) => Start("xdg-open", url);

    public bool IsDark { get; private set; }

    public void ApplyTheme(ThemeMode mode)
    {
        var app = Application.Current!;
        IsDark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => app.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark,
        };
        app.RequestedThemeVariant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        // Simplified logo variant that reads on this background. Used unchanged.
        app.Resources["HeaderLogo"] = (IsDark ? DarkLogo : LightLogo).Value;
    }

    public void RunWhenIdle(Action action) => Dispatcher.UIThread.Post(action, DispatcherPriority.Background);

    private static string EscapePath(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private static Bitmap Asset(string name) => new(AssetLoader.Open(new Uri($"avares://FtpPhotoSort/Assets/Logos/{name}")));

    private static Process? Start(string program, params string[] args)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null; // not installed
        }
    }
}
