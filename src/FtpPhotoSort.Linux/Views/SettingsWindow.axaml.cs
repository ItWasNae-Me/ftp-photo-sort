using Avalonia.Controls;
using Avalonia.Interactivity;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow() : this(new AppSettings()) { }

    private SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        // Some window managers open a dialog without giving it the keyboard.
        Opened += (_, _) => Activate();
        _settings = settings;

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
    public static Task<AppSettings?> Edit(Window owner, AppSettings settings) =>
        new SettingsWindow(settings).ShowDialog<AppSettings?>(owner);

    private void Save_Click(object? sender, RoutedEventArgs e)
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
        Close(_settings);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);

    private async void TestPython_Click(object? sender, RoutedEventArgs e)
    {
        PythonStatusText.Text = "Checking…";
        PythonStatusText.Text = await PythonHelper.TestAsync(PythonPathBox.Text);
    }
}
