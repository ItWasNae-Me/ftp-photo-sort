using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Styling;

namespace FtpPhotoSort.Linux.Views;

/// <summary>Themed message box.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
        // Some window managers open a dialog without giving it the keyboard.
        Opened += (_, _) => Activate();
    }

    private ConfirmDialog(string title, string message) : this()
    {
        TitleText.Text = title;
        MessageText.Text = message;
    }

    /// <summary>Asks before a destructive action. Returns true only if the user clicked the action button.</summary>
    public static Task<bool> Ask(Window owner, string title, string message, string actionText)
    {
        var dialog = new ConfirmDialog(title, message);
        dialog.OkButton.Content = actionText;
        dialog.SideBar[!Shape.FillProperty] = new DynamicResourceExtension("RejectBrush");
        // Default focus on Cancel so Enter doesn't delete by accident.
        dialog.OkButton.IsDefault = false;
        dialog.CancelButton.IsDefault = true;
        dialog.Opened += (_, _) => dialog.CancelButton.Focus();
        return dialog.ShowDialog<bool>(owner);
    }

    public static Task ShowMessage(Window? owner, string title, string message)
    {
        var dialog = new ConfirmDialog(title, message);
        dialog.CancelButton.IsVisible = false;
        dialog.OkButton.IsCancel = true;
        if (Application.Current!.TryGetResource("PrimaryButton", null, out var theme)) dialog.OkButton.Theme = (ControlTheme)theme!;
        if (owner is { IsVisible: true }) return dialog.ShowDialog(owner);
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.Show();
        return Task.CompletedTask;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(true);

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
