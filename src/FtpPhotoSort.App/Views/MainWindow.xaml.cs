using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.App.ViewModels;
using Microsoft.Win32;

namespace FtpPhotoSort.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private Point? _zoomTarget;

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
        vm.PropertyChanged += OnViewModelPropertyChanged;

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

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsZoomed):
            case nameof(MainViewModel.PreviewImage):
                ApplyZoom();
                break;
        }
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

    // ---------- Zoom ----------

    private void Preview_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.IsZoomed && PreviewImage.ActualWidth > 0)
        {
            var p = e.GetPosition(PreviewImage);
            _zoomTarget = new Point(p.X / PreviewImage.ActualWidth, p.Y / PreviewImage.ActualHeight);
        }
        _vm.IsZoomed = !_vm.IsZoomed;
    }

    private void ApplyZoom()
    {
        if (_vm.IsZoomed && _vm.PreviewImage is BitmapSource bmp)
        {
            PreviewImage.Stretch = System.Windows.Media.Stretch.Fill;
            PreviewImage.Width = bmp.PixelWidth;
            PreviewImage.Height = bmp.PixelHeight;
            PreviewScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            PreviewScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            PreviewImage.Cursor = Cursors.ScrollAll;

            var target = _zoomTarget ?? new Point(0.5, 0.5);
            _zoomTarget = null;
            Dispatcher.BeginInvoke(() =>
            {
                PreviewScroller.ScrollToHorizontalOffset(target.X * bmp.PixelWidth - PreviewScroller.ViewportWidth / 2);
                PreviewScroller.ScrollToVerticalOffset(target.Y * bmp.PixelHeight - PreviewScroller.ViewportHeight / 2);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        else
        {
            PreviewImage.Stretch = System.Windows.Media.Stretch.Uniform;
            PreviewImage.Width = double.NaN;
            PreviewImage.Height = double.NaN;
            PreviewScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            PreviewScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            PreviewImage.Cursor = Cursors.Hand;
        }
    }
}
