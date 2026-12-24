using System.Runtime.Versioning;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.Core.Tests;

/// <summary>Skipped (as passes) on Windows, where there is no freedesktop Trash and file names ignore case.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ftp-linux-").FullName;
    private string Home => Path.Combine(_root, "home", "Trash");
    private string Drive => Path.Combine(_root, "my drive");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FreedesktopTrash Trash() => new(Home, () => new[] { "/", Drive }, 1000);

    private static string Create(string path, string text = "photo")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Trash_keeps_the_file_and_where_it_came_from()
    {
        if (!OperatingSystem.IsLinux()) return;
        var photo = Create(Path.Combine(_root, "Été 100%", "IMG 1.jpg"));
        Trash().Move(photo);

        Assert.False(File.Exists(photo));
        Assert.Equal("photo", File.ReadAllText(Path.Combine(Home, "files", "IMG 1.jpg")));
        var info = File.ReadAllLines(Path.Combine(Home, "info", "IMG 1.jpg.trashinfo"));
        Assert.Equal("[Trash Info]", info[0]);
        Assert.EndsWith("/%C3%89t%C3%A9%20100%25/IMG%201.jpg", info[1]);
        Assert.Equal(photo, Uri.UnescapeDataString(info[1]["Path=".Length..]));
        Assert.Matches(@"^DeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", info[2]);
    }

    [Fact]
    public void Trash_never_overwrites_a_file_of_the_same_name()
    {
        if (!OperatingSystem.IsLinux()) return;
        Trash().Move(Create(Path.Combine(_root, "a", "IMG_1.jpg"), "first"));
        Trash().Move(Create(Path.Combine(_root, "b", "IMG_1.jpg"), "second"));
        Assert.Equal("first", File.ReadAllText(Path.Combine(Home, "files", "IMG_1.jpg")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(Home, "files", "IMG_1.2.jpg")));
        Assert.True(File.Exists(Path.Combine(Home, "info", "IMG_1.2.jpg.trashinfo")));
    }

    [Fact]
    public void Photos_on_another_drive_go_to_that_drives_trash()
    {
        if (!OperatingSystem.IsLinux()) return;
        Trash().Move(Create(Path.Combine(Drive, "DCIM", "IMG_1.jpg")));
        var trash = Path.Combine(Drive, ".Trash-1000");
        Assert.True(File.Exists(Path.Combine(trash, "files", "IMG_1.jpg")));
        Assert.Contains("Path=DCIM/IMG_1.jpg", File.ReadAllLines(Path.Combine(trash, "info", "IMG_1.jpg.trashinfo")));
    }

    [Fact]
    public void A_drive_without_a_usable_trash_keeps_the_photo()
    {
        if (!OperatingSystem.IsLinux()) return;
        var photo = Create(Path.Combine(Drive, "IMG_1.jpg"));
        File.WriteAllText(Path.Combine(Drive, ".Trash-1000"), "in the way");
        Assert.ThrowsAny<IOException>(() => Trash().Move(photo));
        Assert.True(File.Exists(photo));
    }

    [Fact]
    public void A_failed_move_leaves_no_record_behind()
    {
        if (!OperatingSystem.IsLinux()) return;
        Directory.CreateDirectory(Path.Combine(_root, "a"));
        Assert.Throws<IOException>(() => Trash().Move(Path.Combine(_root, "a", "gone.jpg")));
        Assert.Empty(Directory.GetFiles(Path.Combine(Home, "info")));
    }

    [Theory]
    [InlineData(@"/media/me/My\040Drive", "/media/me/My Drive")]
    [InlineData(@"/mnt/a\134b", @"/mnt/a\b")]
    [InlineData("/mnt/été", "/mnt/été")]
    public void Mount_points_are_unescaped(string field, string expected)
    {
        if (OperatingSystem.IsLinux()) Assert.Equal(expected, FreedesktopTrash.Unescape(field));
    }

    [Fact]
    public void Names_that_differ_only_in_case_are_different_photos()
    {
        if (!OperatingSystem.IsLinux()) return;
        var items = FileScanner.Pair(new[] { "/p/IMG_1.jpg", "/p/IMG_1.JPG", "/p/IMG_1.CR2", "/p/img_1.jpg" }, stat: _ => (1, DateTime.UnixEpoch));
        Assert.Equal(3, items.Count);
        Assert.Equal(new[] { "/p/IMG_1.CR2" }, items.Single(i => i.CompanionPaths.Count > 0).CompanionPaths);
    }
}
