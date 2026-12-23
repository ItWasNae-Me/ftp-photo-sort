using System.Text.Json;
using System.Text.Json.Serialization;

namespace FtpPhotoSort.Core;

public enum Decision { Undecided, Keep, Reject }

/// <summary>
/// Remembers Keep / Reject marks between sessions, in one file outside the photo folders.
/// A mark is only handed back if the file still holds the same shot, so a new photo that reuses
/// an old file name never inherits a Reject.
/// </summary>
public sealed class DecisionStore
{
    public const int FormatVersion = 1;

    public sealed record Entry
    {
        public Decision Decision { get; init; }
        public DateTime? CaptureTime { get; init; }
        public long Size { get; init; }
        public long WriteTicks { get; init; }
    }

    private sealed record FileModel(int Version, Dictionary<string, Entry> Entries);

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly string _path;
    private readonly object _lock = new();      // guards the dictionaries
    private readonly object _fileLock = new();  // one sync at a time
    private Dictionary<string, Entry> _entries = NewMap<Entry>();
    /// <summary>Changes not written yet. A null entry means "forget this photo".</summary>
    private readonly Dictionary<string, Entry?> _pending = NewMap<Entry?>();

    public DecisionStore(string path) => _path = path;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FtpPhotoSort", "decisions.json");

    public Decision Get(PhotoItem photo)
    {
        lock (_lock)
            return _entries.TryGetValue(photo.PrimaryPath, out var e) && IsSameShot(e, photo) ? e.Decision : Decision.Undecided;
    }

    public void Set(PhotoItem photo, Decision decision)
    {
        if (decision == Decision.Undecided)
        {
            Remove(photo.PrimaryPath);
            return;
        }
        var entry = new Entry
        {
            Decision = decision,
            CaptureTime = photo.Metadata.CaptureTime,
            Size = photo.TotalBytes,
            WriteTicks = photo.FileTime.Ticks,
        };
        lock (_lock)
        {
            _entries[photo.PrimaryPath] = entry;
            _pending[photo.PrimaryPath] = entry;
        }
    }

    public void Remove(string path)
    {
        lock (_lock)
        {
            _entries.Remove(path);
            _pending[path] = null;
        }
    }

    /// <summary>
    /// Merges this session's changes into the file and picks up marks made by another window.
    /// Returns false if the file couldn't be read or written; the changes are then kept for the next try.
    /// </summary>
    public bool Sync()
    {
        lock (_fileLock)
        {
            try
            {
                var merged = ReadFile();
                KeyValuePair<string, Entry?>[] changes;
                lock (_lock) changes = _pending.ToArray();

                if (changes.Length > 0)
                {
                    Apply(merged, changes);
                    WriteFile(merged);
                }

                lock (_lock)
                {
                    // Anything marked again while the file was being written stays pending.
                    foreach (var (path, entry) in changes)
                        if (_pending.TryGetValue(path, out var now) && ReferenceEquals(now, entry)) _pending.Remove(path);
                    Apply(merged, _pending);
                    _entries = merged;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private static void Apply(Dictionary<string, Entry> target, IEnumerable<KeyValuePair<string, Entry?>> changes)
    {
        foreach (var (path, entry) in changes)
        {
            if (entry is null) target.Remove(path);
            else target[path] = entry;
        }
    }

    private Dictionary<string, Entry> ReadFile()
    {
        if (!File.Exists(_path)) return NewMap<Entry>();
        FileModel? model = null;
        try
        {
            using var stream = File.OpenRead(_path);
            model = JsonSerializer.Deserialize<FileModel>(stream, Json);
        }
        catch (JsonException)
        {
        }
        if (model is { Version: > FormatVersion })
            throw new IOException("The marks file was written by a newer version of the app.");
        if (model?.Entries is null)
        {
            // Damaged: put it aside rather than overwrite it, and carry on with what this session knows.
            File.Move(_path, _path + ".damaged", overwrite: true);
            lock (_lock) return new Dictionary<string, Entry>(_entries, StringComparer.OrdinalIgnoreCase);
        }
        return new Dictionary<string, Entry>(model.Entries, StringComparer.OrdinalIgnoreCase);
    }

    private void WriteFile(Dictionary<string, Entry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        using (var stream = File.Create(tmp))
            JsonSerializer.Serialize(stream, new FileModel(FormatVersion, entries), Json);
        File.Move(tmp, _path, overwrite: true);
    }

    /// <summary>Capture time survives edits and copies; without one, the file itself must be unchanged.</summary>
    private static bool IsSameShot(Entry entry, PhotoItem photo) =>
        entry.CaptureTime is not null || photo.Metadata.CaptureTime is not null
            ? entry.CaptureTime == photo.Metadata.CaptureTime
            : entry.Size == photo.TotalBytes && entry.WriteTicks == photo.FileTime.Ticks;

    private static Dictionary<string, T> NewMap<T>() => new(StringComparer.OrdinalIgnoreCase);
}
