using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace FtpPhotoSort.Core.Tests;

/// <summary>
/// The Windows and Linux apps share everything but their screens, so this compares the screens: a button, setting or
/// piece of information added to one has to be added to the other.
/// </summary>
public class ParityTests
{
    private static string Screen(string name, bool linux, [CallerFilePath] string here = "")
    {
        var src = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src");
        var path = linux ? Path.Combine(src, "FtpPhotoSort.Linux", "Views", name + ".axaml") : Path.Combine(src, "FtpPhotoSort.App", "Views", name + ".xaml");
        return Regex.Replace(File.ReadAllText(path), "<!--.*?-->", "", RegexOptions.Singleline);
    }

    private static string[] Find(string xaml, string pattern) =>
        Regex.Matches(xaml, pattern).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToArray();

    private static void AssertSame(string screen, string pattern)
    {
        var windows = Find(Screen(screen, linux: false), pattern);
        Assert.NotEmpty(windows);
        Assert.Equal(windows, Find(Screen(screen, linux: true), pattern));
    }

    [Fact]
    public void Both_main_windows_have_the_same_commands() => AssertSame("MainWindow", @"(\w+Command)[,}]");

    [Fact]
    public void Both_main_windows_show_the_same_photo_details() =>
        AssertSame("MainWindow", @"\bText=""\{Binding ([\w.]+)(?<!EventTitle)[,}]");

    [Fact]
    public void Both_settings_windows_have_the_same_controls() => AssertSame("SettingsWindow", @"x:Name=""(\w+)""");

    [Theory]
    [InlineData("MainWindow")]
    [InlineData("SettingsWindow")]
    [InlineData("ConfirmDialog")]
    public void Both_apps_have_the_same_buttons(string screen)
    {
        string[] Labels(bool linux) => Find(Screen(screen, linux), @"<(?:Toggle)?Button\b[^>]*?\bContent=""([^{""]+)""")
            .Where(label => !label.StartsWith("Show in ", StringComparison.Ordinal)).ToArray(); // "Explorer" / "file manager"
        Assert.NotEmpty(Labels(linux: false));
        Assert.Equal(Labels(linux: false), Labels(linux: true));
    }
}
