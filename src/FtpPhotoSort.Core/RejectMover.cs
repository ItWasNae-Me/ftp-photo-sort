namespace FtpPhotoSort.Core;

/// <summary>Moves rejected photos (with their RAW / sidecar companions) into a folder instead of deleting them.</summary>
public static class RejectMover
{
    public const string DefaultFolderName = "_Rejected";

    /// <summary>
    /// Moves every file of <paramref name="photo"/> under <paramref name="rejectRoot"/>,
    /// keeping its path relative to <paramref name="libraryRoot"/>. Returns the files that could not be moved.
    /// </summary>
    public static IReadOnlyList<string> Move(PhotoItem photo, string libraryRoot, string rejectRoot)
    {
        var failed = new List<string>();
        foreach (var source in photo.AllPaths)
        {
            try
            {
                var relative = Path.GetRelativePath(libraryRoot, source);
                if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                    relative = Path.GetFileName(source);
                var target = UniquePath(Path.Combine(rejectRoot, relative));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(source, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(source);
            }
        }
        return failed;
    }

    internal static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
