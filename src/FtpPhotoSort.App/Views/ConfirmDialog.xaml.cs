using System.Windows;
using FtpPhotoSort.App.Services;

namespace FtpPhotoSort.App.Views;

/// <summary>Themed replacement for MessageBox.</summary>
public partial class ConfirmDialog : Window
{
    private ConfirmDialog(string title, string message)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ThemeService.ApplyTitleBar(this);
    }

    /// <summary>Asks before a destructive action. Returns true only if the user clicked the action button.</summary>
    public static bool Ask(Window? owner, string title, string message, string actionText)
    {
        var dialog = new ConfirmDialog(title, message) { Owner = owner };
        dialog.OkButton.Content = actionText;
        dialog.SideBar.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "RejectBrush");
        // Default focus on Cancel so Enter doesn't delete by accident.
        dialog.OkButton.IsDefault = false;
        dialog.CancelButton.IsDefault = true;
        dialog.Loaded += (_, _) => dialog.CancelButton.Focus();
        return dialog.ShowDialog() == true;
    }

    public static void ShowMessage(Window? owner, string title, string message)
    {
        var dialog = new ConfirmDialog(title, message) { Owner = owner?.IsLoaded == true ? owner : null };
        dialog.CancelButton.Visibility = Visibility.Collapsed;
        dialog.OkButton.Style = (Style)dialog.FindResource("PrimaryButton");
        dialog.ShowDialog();
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
