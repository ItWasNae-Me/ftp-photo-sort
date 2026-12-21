namespace FtpPhotoSort.Core;

public sealed record ScanOptions
{
    public bool Recursive { get; init; } = true;
    public GroupingOptions Grouping { get; init; } = new();
    public bool UsePython { get; init; }
    public string? PythonPath { get; init; }
    public string PythonScriptPath { get; init; } = "";
}

public sealed record ScanResult(
    IReadOnlyList<PhotoItem> Photos,
    IReadOnlyList<PhotoGroup> Groups,
    IReadOnlyList<PhotoEvent> Events,
    string? PythonStatus);

/// <summary>Runs the whole pipeline: find files → read EXIF → hash and score → group.</summary>
public sealed class PhotoLibrary
{
    private readonly IImageLoader _loader;
    private readonly AnalysisCache _cache;

    public PhotoLibrary(IImageLoader loader, AnalysisCache cache)
    {
        _loader = loader;
        _cache = cache;
    }

    public async Task<ScanResult> ScanAsync(string folder, ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new ScanProgress("Finding photos", 0, 0));
        var photos = await Task.Run(() => FileScanner.Scan(folder, options.Recursive, ct), ct);

        int done = 0;
        var parallel = new ParallelOptions
        {
            CancellationToken = ct,
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1),
        };
        await Parallel.ForEachAsync(photos, parallel, (photo, token) =>
        {
            Analyse(photo);
            var n = Interlocked.Increment(ref done);
            if (n % 8 == 0 || n == photos.Count) progress?.Report(new ScanProgress("Analysing", n, photos.Count));
            return ValueTask.CompletedTask;
        });

        string? pythonStatus = null;
        if (options.UsePython)
            pythonStatus = await RunPythonAsync(photos, options, progress, ct);

        _cache.Save();

        progress?.Report(new ScanProgress("Grouping", photos.Count, photos.Count));
        var (groups, events) = Regroup(photos, options.Grouping);
        return new ScanResult(photos, groups, events, pythonStatus);
    }

    /// <summary>Re-runs grouping only (e.g. after the user moves the similarity slider).</summary>
    public static (IReadOnlyList<PhotoGroup> groups, IReadOnlyList<PhotoEvent> events) Regroup(IEnumerable<PhotoItem> photos, GroupingOptions options)
    {
        var groups = Grouper.Group(photos, options);
        var events = Grouper.SplitIntoEvents(groups, options);
        return (groups, events);
    }

    private void Analyse(PhotoItem photo)
    {
        var cached = _cache.Get(photo.PrimaryPath, photo.TotalBytes, photo.FileTime);
        if (cached?.Metadata is not null && cached.Analysis is not null)
        {
            photo.Metadata = cached.Metadata;
            photo.Analysis = cached.Analysis;
            photo.Extended = cached.Extended;
            return;
        }

        photo.Metadata = MetadataReader.Read(photo);
        try
        {
            var gray = _loader.LoadGray(photo.PrimaryPath, ImageAnalyser.AnalysisSize);
            if (gray is not null) photo.Analysis = ImageAnalyser.Analyse(gray);
        }
        catch (Exception)
        {
            // Unreadable / unsupported image: it is still listed and grouped by time.
            photo.Analysis = null;
        }

        if (photo.Analysis is not null)
            _cache.Set(photo.PrimaryPath, photo.TotalBytes, photo.FileTime, photo.Metadata, photo.Analysis, null);
    }

    private async Task<string> RunPythonAsync(IReadOnlyList<PhotoItem> photos, ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var (python, message) = await PythonAnalyser.CreateAsync(options.PythonScriptPath, options.PythonPath, ct);
        if (python is null) return "Python helper unavailable: " + message;

        // OpenCV can't read RAW, so only send the displayable files.
        var todo = photos
            .Where(p => p.Extended is null && FileScanner.DisplayExtensions.Contains(Path.GetExtension(p.PrimaryPath)))
            .ToList();
        if (todo.Count == 0) return "Python helper: " + message;

        var byPath = todo.ToDictionary(p => p.PrimaryPath, StringComparer.OrdinalIgnoreCase);
        var reporter = new Progress<int>(n => progress?.Report(new ScanProgress("Checking faces and eyes", n, todo.Count)));
        var results = await python.AnalyseAsync(byPath.Keys.ToList(), reporter, ct);

        foreach (var (path, ext) in results)
        {
            if (!byPath.TryGetValue(path, out var photo)) continue;
            photo.Extended = ext;
            _cache.Set(photo.PrimaryPath, photo.TotalBytes, photo.FileTime, photo.Metadata, photo.Analysis, ext);
        }
        return $"Python helper: {message} ({results.Count} analysed)";
    }
}
