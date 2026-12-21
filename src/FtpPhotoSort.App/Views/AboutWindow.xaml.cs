using System.Diagnostics;
using System.Reflection;
using System.Windows;
using FtpPhotoSort.App.Services;

namespace FtpPhotoSort.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"Version {version?.ToString(3)}";
        ThemeService.ApplyTitleBar(this);
    }

    private void Site_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://fraser.takes.photos") { UseShellExecute = true });

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
