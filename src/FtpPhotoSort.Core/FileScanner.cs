namespace FtpPhotoSort.Core;

/// <summary>Finds photos in a folder and pairs files that belong to the same shot.</summary>
public static class FileScanner
{
    /// <summary>Formats that can be displayed directly by the Windows and Linux apps.</summary>
    public static readonly HashSet<string> DisplayExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".png", ".tif", ".tiff", ".heic", ".heif", ".webp", ".bmp", ".gif", ".jxr", ".avif"
    };

    /// <summary>Camera RAW formats. On Windows these need the Raw Image Extension.</summary>
    public static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".raf", ".orf", ".rw2",
        ".pef", ".srw", ".x3f", ".3fr", ".iiq", ".rwl", ".erf", ".mef", ".mos", ".kdc", ".dcr"
    };

    /// <summary>Files that travel with a photo but are not images.</summary>
    public static readonly HashSet<string> SidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xmp", ".pp3", ".dop", ".aae"
    };

    public static bool IsImage(string path)
    {
        var ext = Path.GetExtension(path);
        return DisplayExtensions.Contains(ext) || RawExtensions.Contains(ext);
    }

    public static IReadOnlyList<PhotoItem> Scan(string folder, bool recursive, CancellationToken ct = default)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        var files = Directory.EnumerateFiles(folder, "*", options)
            .Where(f => !IsInRejectFolder(folder, f))
            .Where(f =>
            {
                var ext = Path.GetExtension(f);
                return DisplayExtensions.Contains(ext) || RawExtensions.Contains(ext) || SidecarExtensions.Contains(ext);
            });

        return Pair(files, ct);
    }

    /// <summary>Skips anything already moved into a "_Rejected" folder.</summary>
    private static bool IsInRejectFolder(string root, string path)
    {
        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path) ?? root);
        return relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.Equals(RejectMover.DefaultFolderName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// On Linux a folder can hold both IMG_1.jpg and IMG_1.JPG. Those are two photos, not one shot in two formats,
    /// and pairing them would remove both together.
    /// </summary>
    private static IEnumerable<List<string>> SplitSameType(IEnumerable<string> set)
    {
        var shot = new List<string>();
        foreach (var path in set)
        {
            if (IsImage(path) && shot.Any(p => Path.GetExtension(p).Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)))
                yield return new List<string> { path };
            else shot.Add(path);
        }
        yield return shot;
    }

    /// <summary>Groups paths that share directory + base name into single <see cref="PhotoItem"/>s.</summary>
    internal static IReadOnlyList<PhotoItem> Pair(IEnumerable<string> files, CancellationToken ct = default, Func<string, (long size, DateTime time)>? stat = null)
    {
        stat ??= path =>
        {
            var info = new FileInfo(path);
            return (info.Length, info.LastWriteTime);
        };

        var result = new List<PhotoItem>();
        var byStem = files.GroupBy(f => Path.Combine(Path.GetDirectoryName(f) ?? "", Path.GetFileNameWithoutExtension(f)),
                                   AppPaths.Comparer).SelectMany(SplitSameType);

        foreach (var paths in byStem)
        {
            ct.ThrowIfCancellationRequested();
            var primary = paths.FirstOrDefault(p => DisplayExtensions.Contains(Path.GetExtension(p)))
                          ?? paths.FirstOrDefault(p => RawExtensions.Contains(Path.GetExtension(p)));
            if (primary is null) continue; // only sidecars, nothing to show

            var companions = paths.Where(p => !ReferenceEquals(p, primary)).ToList();
            long bytes = 0;
            DateTime time = DateTime.MaxValue;
            foreach (var p in paths)
            {
                try
                {
                    var (size, t) = stat(p);
                    bytes += size;
                    if (p == primary) time = t;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (time == DateTime.MaxValue) time = DateTime.MinValue;
            result.Add(new PhotoItem(primary, companions, bytes, time));
        }

        return result;
    }
}
