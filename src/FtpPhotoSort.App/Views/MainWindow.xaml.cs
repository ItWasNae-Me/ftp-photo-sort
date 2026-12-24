using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.App.ViewModels;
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

        vm.PickFolder = PickFolder;
        vm.Confirm = (title, message, action) => ConfirmDialog.Ask(this, title, message, action);
        vm.Alert = (title, message) => ConfirmDialog.ShowMessage(this, title, message);
        vm.EditSettings = settings => SettingsWindow.Edit(this, settings);
        vm.ShowAbout = () => new AboutWindow { Owner = this }.ShowDialog();

        ThemeService.ApplyTitleBar(this);
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) => _vm.OnClosing();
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

        ICommand? cmd = (e.Key, ctrl) switch
        {
            (Key.O, true) => _vm.OpenFolderCommand,
            (Key.T, true) => _vm.ToggleThemeCommand,
            (Key.Z, true) => _vm.UndoCommand,
            (Key.Delete, true) => _vm.DeleteMarkedCommand,
            (Key.F5, _) => _vm.RescanCommand,
            (Key.Right, false) => _vm.NextPhotoCommand,
            (Key.Left, false) => _vm.PreviousPhotoCommand,
            (Key.Down, false) or (Key.PageDown, false) => _vm.NextGroupCommand,
            (Key.Up, false) or (Key.PageUp, false) => _vm.PreviousGroupCommand,
            (Key.K, false) => _vm.MarkKeepCommand,
            (Key.X, false) or (Key.Delete, false) => _vm.MarkRejectCommand,
            (Key.U, false) or (Key.Back, false) => _vm.ClearMarkCommand,
            (Key.B, false) => _vm.KeepBestRejectRestCommand,
            (Key.Enter, false) => _vm.KeepThisRejectRestCommand,
            (Key.A, false) => _vm.KeepAllCommand,
            (Key.C, false) => _vm.ToggleCompareCommand,
            (Key.P, false) => _vm.PinForCompareCommand,
            (Key.Z, false) => _vm.ToggleZoomCommand,
            _ => null,
        };

        if (cmd is null) return;
        if (!_vm.HasLibrary && cmd != _vm.OpenFolderCommand && cmd != _vm.ToggleThemeCommand) return;
        if (cmd.CanExecute(null)) cmd.Execute(null);
        e.Handled = true;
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
