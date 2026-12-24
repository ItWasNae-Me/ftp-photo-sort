using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.Shared;
using Microsoft.Win32;

namespace FtpPhotoSort.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        vm.PickFolder = () => Task.FromResult(PickFolder());
        vm.Confirm = (title, message, action) => Task.FromResult(ConfirmDialog.Ask(this, title, message, action));
        vm.Alert = (title, message) => ConfirmDialog.ShowMessage(this, title, message);
        vm.EditSettings = settings => Task.FromResult(SettingsWindow.Edit(this, settings));
        vm.ShowAbout = () => new AboutWindow { Owner = this }.ShowDialog();

        ThemeService.ApplyTitleBar(this);
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) =>
        {
            if (!_vm.OnClosing()) ConfirmDialog.ShowMessage(this, MainViewModel.MarksNotSavedTitle, MainViewModel.MarksNotSavedMessage);
        };
    }

    private string? PickFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder of photos",
            InitialDirectory = _vm.Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    // ---------- Keyboard ----------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (KeyMap.Handle(_vm, e.Key.ToString(), ctrl)) e.Handled = true;
    }

    // ---------- Lists ----------

    private void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GroupList.SelectedItem is { } item) GroupList.ScrollIntoView(item);
    }

    private void Filmstrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Filmstrip.SelectedItem is { } item) Filmstrip.ScrollIntoView(item);
    }
}
