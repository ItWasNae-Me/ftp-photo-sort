using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

/// <summary>
/// Removes rejected photos. Never deletes permanently: files go to the Recycle Bin / Trash, or are moved into
/// a "_Rejected" folder inside the library, so a mistake can always be undone.
/// </summary>
public static class DeletionService
{
    public sealed record Outcome(int PhotosRemoved, IReadOnlyList<string> Failed);

    public static Outcome Remove(IEnumerable<PhotoItem> photos, DeleteMode mode, string libraryRoot, Action<string> moveToTrash, IProgress<int>? progress = null)
    {
        var failed = new List<string>();
        int removed = 0;
        var rejectRoot = Path.Combine(libraryRoot, RejectMover.DefaultFolderName);

        foreach (var photo in photos)
        {
            var before = failed.Count;
            if (mode == DeleteMode.MoveToRejectedFolder)
            {
                failed.AddRange(RejectMover.Move(photo, libraryRoot, rejectRoot));
            }
            else
            {
                foreach (var path in photo.AllPaths)
                {
                    try
                    {
                        moveToTrash(path);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        failed.Add(path);
                    }
                }
            }
            if (failed.Count == before) removed++;
            progress?.Report(removed);
        }
        return new Outcome(removed, failed);
    }
}
