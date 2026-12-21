using System.Collections.Concurrent;
using System.Text.Json;

namespace FtpPhotoSort.Core;

/// <summary>
/// Remembers metadata and analysis per file so re-opening a folder is fast.
/// Entries are invalidated when a file's size or modified time changes.
/// </summary>
public sealed class AnalysisCache
{
    public const int FormatVersion = 1;

    public sealed record Entry
    {
        public long Size { get; init; }
        public long WriteTicks { get; init; }
        public PhotoMetadata? Metadata { get; init; }
        public ImageAnalysis? Analysis { get; init; }
        public ExtendedAnalysis? Extended { get; init; }
    }

    private sealed record FileModel(int Version, Dictionary<string, Entry> Entries);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _path;

    public AnalysisCache(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path)) return;
        try
        {
            using var stream = File.OpenRead(path);
            var model = JsonSerializer.Deserialize<FileModel>(stream);
            if (model?.Version == FormatVersion)
                foreach (var kv in model.Entries) _entries[kv.Key] = kv.Value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken cache is only a speed loss; start fresh.
        }
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FtpPhotoSort", "analysis-cache.json");

    public Entry? Get(string path, long size, DateTime writeTime)
    {
        return _entries.TryGetValue(path, out var e) && e.Size == size && e.WriteTicks == writeTime.Ticks ? e : null;
    }

    public void Set(string path, long size, DateTime writeTime, PhotoMetadata metadata, ImageAnalysis? analysis, ExtendedAnalysis? extended)
    {
        _entries[path] = new Entry
        {
            Size = size,
            WriteTicks = writeTime.Ticks,
            Metadata = metadata,
            Analysis = analysis,
            Extended = extended,
        };
    }

    public void Remove(string path) => _entries.TryRemove(path, out _);

    public void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // Drop entries for files that no longer exist so the cache doesn't grow forever.
            var live = _entries.Where(kv => File.Exists(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            var tmp = _path + ".tmp";
            using (var stream = File.Create(tmp))
                JsonSerializer.Serialize(stream, new FileModel(FormatVersion, live));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
