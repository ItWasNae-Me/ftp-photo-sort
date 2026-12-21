using System.IO;
using System.Windows;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    private SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        ThemeService.ApplyTitleBar(this);

        SensitivitySlider.Value = settings.Sensitivity;
        BurstSlider.Value = settings.BurstSeconds;
        GapSlider.Value = settings.MaxGapMinutes;
        RecursiveBox.IsChecked = settings.Recursive;
        HideSinglesBox.IsChecked = settings.HideSingles;
        RecycleRadio.IsChecked = settings.DeleteMode == DeleteMode.RecycleBin;
        MoveRadio.IsChecked = settings.DeleteMode == DeleteMode.MoveToRejectedFolder;
        ThemeSystemRadio.IsChecked = settings.Theme == ThemeMode.System;
        ThemeLightRadio.IsChecked = settings.Theme == ThemeMode.Light;
        ThemeDarkRadio.IsChecked = settings.Theme == ThemeMode.Dark;
        PythonBox.IsChecked = settings.UsePython;
        PythonPathBox.Text = settings.PythonPath ?? "";
    }

    /// <summary>Shows the dialog; returns the edited settings, or null if cancelled.</summary>
    public static AppSettings? Edit(Window owner, AppSettings settings)
    {
        var window = new SettingsWindow(settings) { Owner = owner };
        return window.ShowDialog() == true ? window._settings : null;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.Sensitivity = (int)SensitivitySlider.Value;
        _settings.BurstSeconds = (int)BurstSlider.Value;
        _settings.MaxGapMinutes = (int)GapSlider.Value;
        _settings.Recursive = RecursiveBox.IsChecked == true;
        _settings.HideSingles = HideSinglesBox.IsChecked == true;
        _settings.DeleteMode = MoveRadio.IsChecked == true ? DeleteMode.MoveToRejectedFolder : DeleteMode.RecycleBin;
        _settings.Theme = ThemeLightRadio.IsChecked == true ? ThemeMode.Light
                        : ThemeDarkRadio.IsChecked == true ? ThemeMode.Dark
                        : ThemeMode.System;
        _settings.UsePython = PythonBox.IsChecked == true;
        _settings.PythonPath = string.IsNullOrWhiteSpace(PythonPathBox.Text) ? null : PythonPathBox.Text.Trim();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private async void TestPython_Click(object sender, RoutedEventArgs e)
    {
        PythonStatusText.Text = "Checking…";
        var script = Path.Combine(AppContext.BaseDirectory, "python", "ftp_analyse.py");
        var path = string.IsNullOrWhiteSpace(PythonPathBox.Text) ? null : PythonPathBox.Text.Trim();
        var (analyser, message) = await PythonAnalyser.CreateAsync(script, path);
        PythonStatusText.Text = analyser is null
            ? "Not ready: " + message
            : $"Ready ({analyser.Description}): {message}";
    }
}
