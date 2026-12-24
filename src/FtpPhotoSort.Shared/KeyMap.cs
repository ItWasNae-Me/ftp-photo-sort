using System.Windows.Input;

namespace FtpPhotoSort.Shared;

/// <summary>Keyboard shortcuts, the same on Windows and Linux.</summary>
public static class KeyMap
{
    /// <param name="key">The key's name in WPF or Avalonia, which share their names. A few keys have two.</param>
    /// <returns>True if the key is a shortcut and has been dealt with.</returns>
    public static bool Handle(MainViewModel vm, string key, bool ctrl)
    {
        ICommand? cmd = (key, ctrl) switch
        {
            ("O", true) => vm.OpenFolderCommand,
            ("T", true) => vm.ToggleThemeCommand,
            ("Z", true) => vm.UndoCommand,
            ("Delete", true) => vm.DeleteMarkedCommand,
            ("F5", _) => vm.RescanCommand,
            ("Right", false) => vm.NextPhotoCommand,
            ("Left", false) => vm.PreviousPhotoCommand,
            ("Down" or "PageDown" or "Next", false) => vm.NextGroupCommand,
            ("Up" or "PageUp" or "Prior", false) => vm.PreviousGroupCommand,
            ("K", false) => vm.MarkKeepCommand,
            ("X" or "Delete", false) => vm.MarkRejectCommand,
            ("U" or "Back", false) => vm.ClearMarkCommand,
            ("B", false) => vm.KeepBestRejectRestCommand,
            ("Enter" or "Return", false) => vm.KeepThisRejectRestCommand,
            ("A", false) => vm.KeepAllCommand,
            ("C", false) => vm.ToggleCompareCommand,
            ("P", false) => vm.PinForCompareCommand,
            ("Z", false) => vm.ToggleZoomCommand,
            _ => null,
        };

        if (cmd is null) return false;
        if (!vm.HasLibrary && cmd != vm.OpenFolderCommand && cmd != vm.ToggleThemeCommand) return false;
        if (cmd.CanExecute(null)) cmd.Execute(null);
        return true;
    }
}
