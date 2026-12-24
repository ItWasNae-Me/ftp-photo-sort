using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FtpPhotoSort.Linux.Services;
using FtpPhotoSort.Shared;

namespace FtpPhotoSort.Linux.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow() : this(new MainViewModel(new LinuxPlatform())) { }

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        vm.PickFolder = PickFolderAsync;
        vm.Confirm = (title, message, action) => ConfirmDialog.Ask(this, title, message, action);
        vm.Alert = (title, message) => _ = ConfirmDialog.ShowMessage(this, title, message);
        vm.EditSettings = settings => SettingsWindow.Edit(this, settings);
        vm.ShowAbout = () => _ = new AboutWindow(vm.Platform).ShowDialog(this);

        // Tunnelling, so the lists and buttons don't take the keys first.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        Closing += OnClosing;
    }

    private async Task<string?> PickFolderAsync()
    {
        var start = _vm.Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder of photos",
            SuggestedStartLocation = Directory.Exists(start) ? await StorageProvider.TryGetFolderFromPathAsync(start) : null,
        });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox) return;
        if (KeyMap.Handle(_vm, e.Key.ToString(), e.KeyModifiers.HasFlag(KeyModifiers.Control))) e.Handled = true;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_vm.OnClosing()) return;
        // Dialogs don't block here as they do on Windows, so stay open until the message has been read.
        e.Cancel = true;
        Closing -= OnClosing;
        await ConfirmDialog.ShowMessage(this, MainViewModel.MarksNotSavedTitle, MainViewModel.MarksNotSavedMessage);
        Close();
    }

    // ---------- Lists ----------

    /// <summary>The event headings live inside the first row of each event; clicking one shouldn't select the row.</summary>
    private void EventHeading_PointerPressed(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    private void GroupList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (GroupList.SelectedItem is { } item) GroupList.ScrollIntoView(item);
    }

    private void Filmstrip_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Filmstrip.SelectedItem is { } item) Filmstrip.ScrollIntoView(item);
    }
}
