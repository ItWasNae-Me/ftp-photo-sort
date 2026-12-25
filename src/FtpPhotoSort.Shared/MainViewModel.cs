using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

public sealed partial class MainViewModel : ObservableObject
{
    private const int PreviewSize = 2560;

    private readonly IAppPlatform _platform;
    private readonly IPhotoLoader _loader;
    private readonly AnalysisCache _cache = new(AnalysisCache.DefaultPath);
    private readonly DecisionStore _decisions;
    private readonly DecisionHistory _history = new();
    private readonly PreviewCache _previews = new(12);
    // Full-size photos run to hundreds of MB each, so only keep the two in Compare plus one, and decode one at a time.
    private readonly PreviewCache _fullSize = new(3);
    private readonly SemaphoreSlim _fullSizeGate = new(1);
    private readonly Dictionary<string, PhotoViewModel> _photoVms = new(AppPaths.Comparer);
    private List<PhotoItem> _photos = new();
    private bool _savePending;
    private bool _closing;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _previewCts;

    public MainViewModel(IAppPlatform platform, DecisionStore? decisions = null)
    {
        _platform = platform;
        _loader = platform.Loader;
        _decisions = decisions ?? new DecisionStore(DecisionStore.DefaultPath);
        Settings = AppSettings.Load();
    }

    // ---------- Hooks supplied by the window (keeps dialogs out of the view model) ----------
    public Func<Task<string?>>? PickFolder { get; set; }
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }
    public Action<string, string>? Alert { get; set; }
    public Func<AppSettings, Task<AppSettings?>>? EditSettings { get; set; }
    public Action? ShowAbout { get; set; }

    public IAppPlatform Platform => _platform;

    public AppSettings Settings { get; private set; }

    /// <summary>Every group, in time order.</summary>
    private readonly List<GroupViewModel> _groups = new();

    /// <summary>The groups in the list on the left: all of them, or without the single photos.</summary>
    public ObservableCollection<GroupViewModel> VisibleGroups { get; } = new();

    [ObservableProperty] private string? _folderPath;
    [ObservableProperty] private bool _hasLibrary;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "OPEN A FOLDER TO START";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private double _progressMax = 1;
    [ObservableProperty] private bool _progressIndeterminate;
    [ObservableProperty] private string? _pythonStatus;

    [ObservableProperty] private GroupViewModel? _selectedGroup;
    [ObservableProperty] private PhotoViewModel? _selectedPhoto;
    [ObservableProperty] private PhotoViewModel? _comparePhoto;
    [ObservableProperty] private LoadedImage? _previewImage;
    [ObservableProperty] private LoadedImage? _compareImage;
    [ObservableProperty] private bool _isPreviewLoading;
    [ObservableProperty] private bool _isCompareMode;
    [ObservableProperty] private bool _isZoomed;
    /// <summary>The spot being looked at when zoomed (0..1 each way). Shared by both Compare panes and kept from photo to photo.</summary>
    [ObservableProperty] private ZoomPoint _zoomCenter = ZoomPoint.Middle;
    [ObservableProperty] private string _zoomText = "";

    [ObservableProperty] private int _markedCount;
    [ObservableProperty] private string _markedSizeText = "0 B";
    [ObservableProperty] private int _groupCount;
    [ObservableProperty] private int _photoCount;
    [ObservableProperty] private int _reviewedCount;
    /// <summary>Says how many photos the filter leaves out, so they don't seem to be missing. Empty if none.</summary>
    [ObservableProperty] private string _hiddenText = "";

    public bool HasMarked => MarkedCount > 0;
    partial void OnMarkedCountChanged(int value) => OnPropertyChanged(nameof(HasMarked));

    public bool HideSingles
    {
        get => Settings.HideSingles;
        set
        {
            if (Settings.HideSingles == value) return;
            Settings.HideSingles = value;
            Settings.Save();
            OnPropertyChanged();
            RefreshGroups();
        }
    }

    public string DeleteModeText => Settings.DeleteMode == DeleteMode.RecycleBin ? _platform.TrashName : $"{RejectMover.DefaultFolderName} folder";

    // ================= Loading =================

    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        if (PickFolder is null) return;
        var folder = await PickFolder();
        if (string.IsNullOrEmpty(folder)) return;
        await ScanAsync(folder);
    }

    [RelayCommand]
    private async Task RescanAsync()
    {
        if (FolderPath is { } folder) await ScanAsync(folder);
    }

    public async Task ScanAsync(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Alert?.Invoke("Folder not found", folder);
            return;
        }

        _scanCts?.Cancel();
        var cts = _scanCts = new CancellationTokenSource();
        bool newFolder = !AppPaths.Comparer.Equals(folder, FolderPath);
        FolderPath = folder;
        IsBusy = true;
        ProgressIndeterminate = true;
        StatusText = "FINDING PHOTOS";

        var progress = new Progress<ScanProgress>(p =>
        {
            if (cts.IsCancellationRequested) return;
            ProgressIndeterminate = p.Total == 0;
            ProgressMax = Math.Max(1, p.Total);
            ProgressValue = p.Done;
            StatusText = p.Total == 0 ? p.Stage.ToUpperInvariant() : $"{p.Stage.ToUpperInvariant()} {p.Done}/{p.Total}";
        });

        try
        {
            var library = new PhotoLibrary(_loader, _cache);
            var options = new ScanOptions
            {
                Recursive = Settings.Recursive,
                Grouping = Settings.ToGroupingOptions(),
                UsePython = Settings.UsePython,
                PythonPath = Settings.PythonPath,
                PythonScriptPath = PythonHelper.ScriptPath,
            };
            var result = await library.ScanAsync(folder, options, progress, cts.Token);
            bool marksRead = await Task.Run(_decisions.Sync);
            if (cts.IsCancellationRequested) return;

            if (newFolder)
            {
                _history.Clear();
                UndoCommand.NotifyCanExecuteChanged();
            }
            _photos = result.Photos.ToList();
            PythonStatus = result.PythonStatus;
            BuildGroups(result.Groups, result.Events);

            Settings.LastFolder = folder;
            Settings.Save();
            HasLibrary = true;
            StatusText = _photos.Count == 0 ? "NO PHOTOS FOUND"
                : !marksRead ? "COULDN'T READ SAVED MARKS"
                : newFolder && _photoVms.Values.Count(p => p.Decision != Decision.Undecided) is > 0 and var n ? $"RESTORED {n} MARK{(n == 1 ? "" : "S")}"
                : "READY";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Alert?.Invoke("Couldn't read the folder", ex.Message);
            StatusText = "SCAN FAILED";
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cts))
            {
                IsBusy = false;
                ProgressIndeterminate = false;
            }
        }
    }

    [RelayCommand]
    private void CancelScan()
    {
        _scanCts?.Cancel();
        IsBusy = false;
        StatusText = "CANCELLED";
    }

    /// <summary>Rebuilds groups without re-reading files (after a settings change).</summary>
    private void Regroup()
    {
        if (_photos.Count == 0) return;
        var (groups, events) = PhotoLibrary.Regroup(_photos, Settings.ToGroupingOptions());
        BuildGroups(groups, events);
    }

    private void BuildGroups(IReadOnlyList<PhotoGroup> groups, IReadOnlyList<PhotoEvent> events)
    {
        foreach (var vm in _photoVms.Values) vm.PropertyChanged -= OnPhotoPropertyChanged;
        _photoVms.Clear();
        _previews.Clear();
        _fullSize.Clear();
        SelectedGroup = null;
        VisibleGroups.Clear();
        _groups.Clear();

        var eventOf = events.SelectMany(e => e.Groups.Select(g => (g, e))).ToDictionary(x => x.g, x => x.e);
        foreach (var group in groups)
        {
            var photoVms = group.Photos.Select(p =>
            {
                var vm = new PhotoViewModel(p, _loader) { Decision = _decisions.Get(p) };
                vm.PropertyChanged += OnPhotoPropertyChanged;
                _photoVms[p.PrimaryPath] = vm;
                return vm;
            }).ToList();
            _groups.Add(new GroupViewModel(group, eventOf[group], photoVms));
        }

        UpdateVisibleGroups();
        UpdateCounts();
        // Carry on from the first group that still needs a decision.
        SelectedGroup = VisibleGroups.FirstOrDefault(g => !g.IsReviewed) ?? VisibleGroups.FirstOrDefault();
    }

    private void OnPhotoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PhotoViewModel.Decision) || sender is not PhotoViewModel photo) return;
        _decisions.Set(photo.Model, photo.Decision);
        _ = SaveMarksSoonAsync();
        UpdateCounts();
    }

    /// <summary>Saves a second after the first unsaved mark, so a run of marks is written once.</summary>
    private async Task SaveMarksSoonAsync()
    {
        if (_savePending) return;
        _savePending = true;
        await Task.Delay(TimeSpan.FromSeconds(1));
        _savePending = false;
        if (_closing) return; // saved on the way out
        if (!await Task.Run(_decisions.Sync)) StatusText = "MARKS NOT SAVED";
    }

    /// <summary>Brings the list in line with the filter, touching only the rows that change so the scroll position is kept.</summary>
    private void UpdateVisibleGroups()
    {
        int at = 0;
        int? eventId = null;
        foreach (var g in _groups)
        {
            bool show = !HideSingles || !g.IsSingle || g.HasRejects;
            bool shown = at < VisibleGroups.Count && ReferenceEquals(VisibleGroups[at], g);
            if (show)
            {
                g.StartsEvent = g.EventId != eventId;
                eventId = g.EventId;
                if (!shown) VisibleGroups.Insert(at, g);
                at++;
            }
            else if (shown) VisibleGroups.RemoveAt(at);
        }
    }

    private void UpdateCounts()
    {
        var marked = _photoVms.Values.Where(p => p.IsReject).ToList();
        MarkedCount = marked.Count;
        MarkedSizeText = Format.Bytes(marked.Sum(p => p.Model.TotalBytes));
        GroupCount = VisibleGroups.Count;
        PhotoCount = _photoVms.Count;
        int hidden = PhotoCount - VisibleGroups.Sum(g => g.Count);
        HiddenText = hidden == 0 ? "" : $"{hidden} single photo{(hidden == 1 ? "" : "s")} hidden";
        ReviewedCount = VisibleGroups.Count(g => g.IsReviewed);
    }

    // ================= Selection & preview =================

    partial void OnSelectedGroupChanged(GroupViewModel? oldValue, GroupViewModel? newValue)
    {
        if (oldValue is not null)
            foreach (var p in oldValue.Photos)
                if (!ReferenceEquals(p, oldValue.Best)) p.ReleaseThumbnail();

        var first = newValue?.Best ?? newValue?.Photos.FirstOrDefault();
        ComparePhoto = newValue?.Best;
        SelectedPhoto = first;
        IsZoomed = false;
        ZoomCenter = ZoomPoint.Middle;
        _fullSize.Clear();

        // The filmstrip swaps its items after this runs and may clear its selection; put it back.
        _platform.RunWhenIdle(() =>
        {
            if (ReferenceEquals(SelectedGroup, newValue) && newValue is not null
                && (SelectedPhoto is null || !newValue.Photos.Contains(SelectedPhoto)))
                SelectedPhoto = first;
        });
    }

    /// <summary>Refreshes the filtered list and makes sure something is still selected.</summary>
    private void RefreshGroups()
    {
        var keep = SelectedGroup;
        UpdateVisibleGroups();
        SelectedGroup = keep is not null && VisibleGroups.Contains(keep) ? keep : VisibleGroups.FirstOrDefault();
        UpdateCounts();
    }

    partial void OnSelectedPhotoChanged(PhotoViewModel? value) => _ = LoadPreviewsAsync();
    partial void OnComparePhotoChanged(PhotoViewModel? value) => _ = LoadPreviewsAsync();
    partial void OnIsCompareModeChanged(bool value) => _ = LoadPreviewsAsync();
    partial void OnIsZoomedChanged(bool value) => _ = LoadPreviewsAsync();

    private async Task LoadPreviewsAsync()
    {
        _previewCts?.Cancel();
        var cts = _previewCts = new CancellationTokenSource();
        var main = SelectedPhoto;
        var compare = IsCompareMode ? ComparePhoto : null;

        PreviewImage = main is null ? null : BestCached(main);
        CompareImage = compare is null ? null : BestCached(compare);
        IsPreviewLoading = main is not null && PreviewImage is null;
        UpdateZoomText(loading: true);

        try
        {
            if (main is not null && PreviewImage is null)
            {
                var img = await LoadPreviewAsync(main);
                if (cts.IsCancellationRequested) return;
                PreviewImage = img;
            }
            IsPreviewLoading = false;
            if (compare is not null && CompareImage is null)
            {
                var img = await LoadPreviewAsync(compare);
                if (cts.IsCancellationRequested) return;
                CompareImage = img;
            }

            // At 100% the preview stands in, enlarged, until the full-size photo is decoded.
            if (IsZoomed)
            {
                if (main is not null && PreviewImage is { IsFullSize: false })
                {
                    var img = await LoadFullSizeAsync(main, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    PreviewImage = img ?? PreviewImage;
                }
                if (compare is not null && CompareImage is { IsFullSize: false })
                {
                    var img = await LoadFullSizeAsync(compare, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    CompareImage = img ?? CompareImage;
                }
                UpdateZoomText(loading: false);
            }

            // Warm up the neighbours so arrowing through a burst feels instant.
            if (SelectedGroup is { } g && main is not null)
            {
                int i = g.Photos.IndexOf(main);
                foreach (var n in new[] { i + 1, i - 1 })
                {
                    if (cts.IsCancellationRequested) return;
                    if (n >= 0 && n < g.Photos.Count) await LoadPreviewAsync(g.Photos[n]);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_previewCts, cts)) IsPreviewLoading = false;
        }
    }

    private void UpdateZoomText(bool loading)
    {
        bool full = PreviewImage is not { IsFullSize: false } && CompareImage is not { IsFullSize: false };
        ZoomText = full ? "100%" : loading ? "LOADING FULL SIZE" : "PREVIEW ONLY";
    }

    private LoadedImage? BestCached(PhotoViewModel photo)
    {
        var path = photo.Model.PrimaryPath;
        return (IsZoomed ? _fullSize.Get(path) : null) ?? _previews.Get(path);
    }

    private async Task<LoadedImage?> LoadPreviewAsync(PhotoViewModel photo)
    {
        var path = photo.Model.PrimaryPath;
        if (_previews.Get(path) is { } cached) return cached;
        var image = await Task.Run(() => _loader.Load(path, PreviewSize));
        if (image is not null) _previews.Add(path, image);
        return image;
    }

    private async Task<LoadedImage?> LoadFullSizeAsync(PhotoViewModel photo, CancellationToken ct)
    {
        await _fullSizeGate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var path = photo.Model.PrimaryPath;
            if (_fullSize.Get(path) is { } cached) return cached;
            var image = await Task.Run(() => _loader.Load(path));
            // If the user has moved on to another group, don't hold on to it.
            if (image is not null && !ct.IsCancellationRequested) _fullSize.Add(path, image);
            return image;
        }
        finally
        {
            _fullSizeGate.Release();
        }
    }

    // ================= Navigation =================

    [RelayCommand]
    private void NextPhoto() => MovePhoto(+1);

    [RelayCommand]
    private void PreviousPhoto() => MovePhoto(-1);

    private void MovePhoto(int delta)
    {
        if (SelectedGroup is not { } g || g.Photos.Count == 0) return;
        int i = SelectedPhoto is null ? 0 : g.Photos.IndexOf(SelectedPhoto);
        SelectedPhoto = g.Photos[Math.Clamp(i + delta, 0, g.Photos.Count - 1)];
    }

    [RelayCommand]
    private void NextGroup() => MoveGroup(+1);

    [RelayCommand]
    private void PreviousGroup() => MoveGroup(-1);

    private void MoveGroup(int delta)
    {
        if (VisibleGroups.Count == 0) return;
        int i = SelectedGroup is null ? -1 : VisibleGroups.IndexOf(SelectedGroup);
        SelectedGroup = VisibleGroups[Math.Clamp(i + delta, 0, VisibleGroups.Count - 1)];
    }

    // ================= Decisions =================

    [RelayCommand]
    private void MarkKeep() => Mark(Decision.Keep);

    [RelayCommand]
    private void MarkReject() => Mark(Decision.Reject);

    [RelayCommand]
    private void ClearMark() => Mark(Decision.Undecided);

    private void Mark(Decision decision)
    {
        if (SelectedPhoto is not { } photo) return;
        Apply(new[] { photo }, _ => decision);
        if (decision != Decision.Undecided) MovePhoto(+1);
    }

    /// <summary>Marks photos as one step that Undo takes back in one go.</summary>
    private void Apply(IReadOnlyList<PhotoViewModel> photos, Func<PhotoViewModel, Decision> decide)
    {
        var changed = photos.Where(p => p.Decision != decide(p)).ToList();
        _history.Record(changed.Select(p => new DecisionHistory.Change(p.Model.PrimaryPath, p.Decision)).ToList());
        foreach (var p in changed) p.Decision = decide(p);
        UndoCommand.NotifyCanExecuteChanged();
    }

    private bool CanUndo() => _history.CanUndo;

    /// <summary>Takes back the last mark (or group of marks) and shows the photo it was on.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        var changes = _history.Undo(_photoVms.ContainsKey);
        UndoCommand.NotifyCanExecuteChanged();
        if (changes.Count == 0) return;
        foreach (var c in changes) _photoVms[c.Path].Decision = c.Before;

        var first = _photoVms[changes[0].Path];
        if (VisibleGroups.FirstOrDefault(g => g.Photos.Contains(first)) is not { } group) return;
        bool sameGroup = ReferenceEquals(SelectedGroup, group);
        SelectedGroup = group;
        if (changes.Count == 1 || !sameGroup) SelectedPhoto = changes.Count == 1 ? first : group.Best;
    }

    /// <summary>Keeps the suggested best photo and marks every other photo in the group for deletion.</summary>
    [RelayCommand]
    private void KeepBestRejectRest()
    {
        if (SelectedGroup?.Best is { } best) KeepOnly(best);
    }

    /// <summary>Keeps the photo on screen and marks the rest of the group for deletion.</summary>
    [RelayCommand]
    private void KeepThisRejectRest()
    {
        if (SelectedPhoto is { } photo) KeepOnly(photo);
    }

    private void KeepOnly(PhotoViewModel keeper)
    {
        if (SelectedGroup is not { } g) return;
        Apply(g.Photos, p => ReferenceEquals(p, keeper) ? Decision.Keep : Decision.Reject);
        MoveGroup(+1);
    }

    [RelayCommand]
    private void KeepAll()
    {
        if (SelectedGroup is not { } g) return;
        Apply(g.Photos, _ => Decision.Keep);
        MoveGroup(+1);
    }

    [RelayCommand]
    private void ResetGroup()
    {
        if (SelectedGroup is not { } g) return;
        Apply(g.Photos, _ => Decision.Undecided);
    }

    [RelayCommand]
    private void ToggleCompare() => IsCompareMode = !IsCompareMode;

    [RelayCommand]
    private void ToggleZoom() => IsZoomed = !IsZoomed;

    /// <summary>Pins the current photo on the left of the compare view.</summary>
    [RelayCommand]
    private void PinForCompare()
    {
        if (SelectedPhoto is null) return;
        ComparePhoto = SelectedPhoto;
        IsCompareMode = true;
    }

    // ================= Deleting =================

    [RelayCommand]
    private async Task DeleteMarkedAsync()
    {
        if (FolderPath is not { } root) return;
        var marked = _photoVms.Values.Where(p => p.IsReject).ToList();
        if (marked.Count == 0) return;

        var emptied = _groups.Count(g => g.AllRejected);
        var where = Settings.DeleteMode == DeleteMode.RecycleBin
            ? $"They will go to the {_platform.TrashName}, so you can restore them from there."
            : $"They will be moved into the \"{RejectMover.DefaultFolderName}\" folder inside {root}.";
        var warning = emptied > 0
            ? $"\n\nHeads up: in {emptied} group{(emptied == 1 ? "" : "s")} every photo is marked, so nothing from that moment will be left."
            : "";
        var companions = marked.Sum(p => p.Model.CompanionPaths.Count);
        var extra = companions > 0 ? $" (plus {companions} matching RAW / sidecar file{(companions == 1 ? "" : "s")})" : "";

        if (Confirm is null || !await Confirm(
                $"Remove {marked.Count} photo{(marked.Count == 1 ? "" : "s")}?",
                $"{marked.Count} photo{(marked.Count == 1 ? "" : "s")}{extra}, {MarkedSizeText} in total.\n\n{where}{warning}",
                Settings.DeleteMode == DeleteMode.RecycleBin ? $"Move to {_platform.TrashName}" : "Move to folder"))
            return;

        IsBusy = true;
        ProgressIndeterminate = false;
        ProgressMax = marked.Count;
        ProgressValue = 0;
        StatusText = "REMOVING";
        var progress = new Progress<int>(n => { ProgressValue = n; StatusText = $"REMOVING {n}/{marked.Count}"; });

        // Stop showing images we're about to remove (file handles are not held, but this avoids flicker).
        _previews.Clear();
        _fullSize.Clear();

        var mode = Settings.DeleteMode;
        var outcome = await Task.Run(() => DeletionService.Remove(marked.Select(p => p.Model), mode, root, _platform.MoveToTrash, progress));

        var failed = new HashSet<string>(outcome.Failed, AppPaths.Comparer);
        var removedSet = marked.Where(p => !p.Model.AllPaths.Any(failed.Contains)).ToList();
        var current = SelectedGroup;

        foreach (var vm in removedSet)
        {
            vm.PropertyChanged -= OnPhotoPropertyChanged;
            _photoVms.Remove(vm.Model.PrimaryPath);
            _photos.Remove(vm.Model);
            _cache.Remove(vm.Model.PrimaryPath);
            _decisions.Remove(vm.Model.PrimaryPath);
            foreach (var g in _groups.Where(g => g.Photos.Contains(vm))) g.Remove(vm);
        }
        foreach (var g in _groups.Where(g => g.Photos.Count == 0).ToList())
        {
            _groups.Remove(g);
            VisibleGroups.Remove(g);
        }

        _ = SaveMarksSoonAsync();

        RefreshGroups();
        if (SelectedGroup is { } sg && (SelectedPhoto is null || !sg.Photos.Contains(SelectedPhoto)))
        {
            sg.UpdateBest();
            SelectedPhoto = sg.Best;
            ComparePhoto = sg.Best;
        }
        else if (current is not null && ReferenceEquals(SelectedGroup, current)) _ = LoadPreviewsAsync();

        IsBusy = false;
        StatusText = $"REMOVED {removedSet.Count}";
        if (outcome.Failed.Count > 0)
            Alert?.Invoke("Some files couldn't be removed",
                string.Join("\n", outcome.Failed.Take(15)) + (outcome.Failed.Count > 15 ? $"\n…and {outcome.Failed.Count - 15} more" : ""));
    }

    // ================= Misc =================

    [RelayCommand]
    private void ShowInFileManager()
    {
        if (SelectedPhoto is null) return;
        _platform.ShowInFileManager(SelectedPhoto.Model.PrimaryPath);
    }

    [RelayCommand]
    private void OpenMap()
    {
        if (SelectedPhoto?.Model.Metadata.Location is not { } l) return;
        var lat = l.Latitude.ToString("0.000000", CultureInfo.InvariantCulture);
        var lon = l.Longitude.ToString("0.000000", CultureInfo.InvariantCulture);
        _platform.OpenUrl($"https://www.openstreetmap.org/?mlat={lat}&mlon={lon}#map=17/{lat}/{lon}");
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        Settings.Theme = _platform.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        Settings.Save();
        ApplyTheme(Settings.Theme);
    }

    public void ApplyTheme(ThemeMode mode)
    {
        _platform.ApplyTheme(mode);
        OnPropertyChanged(nameof(ThemeButtonText));
    }

    public string ThemeButtonText => _platform.IsDark ? "Light mode" : "Dark mode";

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        if (EditSettings is null) return;
        var edited = await EditSettings(Settings.Clone());
        if (edited is null) return;

        bool regroup = edited.Sensitivity != Settings.Sensitivity
                       || edited.BurstSeconds != Settings.BurstSeconds
                       || edited.MaxGapMinutes != Settings.MaxGapMinutes;
        bool rescan = edited.Recursive != Settings.Recursive
                      || (edited.UsePython && !Settings.UsePython)
                      || (edited.UsePython && edited.PythonPath != Settings.PythonPath);
        bool themeChanged = edited.Theme != Settings.Theme;

        Settings = edited;
        Settings.Save();
        OnPropertyChanged(nameof(HideSingles));
        OnPropertyChanged(nameof(DeleteModeText));
        if (themeChanged) ApplyTheme(Settings.Theme);

        if (rescan && FolderPath is not null) await RescanAsync();
        else if (regroup) Regroup();
        else RefreshGroups();
    }

    [RelayCommand]
    private void About() => ShowAbout?.Invoke();

    public const string MarksNotSavedTitle = "Marks not saved";
    public const string MarksNotSavedMessage = "Your latest Keep and Reject marks couldn't be saved, so they won't be there next time.";

    /// <summary>Saves everything. Returns false if the marks couldn't be saved, which the window then tells the user.</summary>
    public bool OnClosing()
    {
        _scanCts?.Cancel();
        _closing = true;
        Settings.Save();
        return _decisions.Sync();
    }
}

/// <summary>Small most-recently-used cache of decoded previews.</summary>
internal sealed class PreviewCache
{
    private readonly int _capacity;
    private readonly LinkedList<(string key, LoadedImage image)> _items = new();
    private readonly object _lock = new();

    public PreviewCache(int capacity) => _capacity = capacity;

    public LoadedImage? Get(string key)
    {
        lock (_lock)
        {
            var node = _items.First;
            while (node is not null)
            {
                if (AppPaths.Comparer.Equals(node.Value.key, key))
                {
                    _items.Remove(node);
                    _items.AddFirst(node);
                    return node.Value.image;
                }
                node = node.Next;
            }
            return null;
        }
    }

    public void Add(string key, LoadedImage image)
    {
        lock (_lock)
        {
            for (var node = _items.First; node is not null; node = node.Next)
            {
                if (!AppPaths.Comparer.Equals(node.Value.key, key)) continue;
                _items.Remove(node);
                break;
            }
            _items.AddFirst((key, image));
            while (_items.Count > _capacity) _items.RemoveLast();
        }
    }

    public void Clear()
    {
        lock (_lock) _items.Clear();
    }
}
