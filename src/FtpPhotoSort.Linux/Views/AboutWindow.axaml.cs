using System.Reflection;
using Avalonia.Controls;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}";
        // Some window managers open a dialog without giving it the keyboard.
        Opened += (_, _) => Activate();
        CloseButton.Click += (_, _) => Close();
    }

    public AboutWindow(IAppPlatform platform) : this() =>
        SiteButton.Click += (_, _) => platform.OpenUrl("https://fraser.takes.photos");
}
