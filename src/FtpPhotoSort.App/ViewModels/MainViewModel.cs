using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FtpPhotoSort.App.Services;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private const int PreviewSize = 2560;

    private readonly WicImageLoader _loader = new();
    private readonly AnalysisCache _cache = new(AnalysisCache.DefaultPath);
    private readonly PreviewCache _previews = new(12);
    private readonly Dictionary<string, PhotoViewModel> _photoVms = new(StringComparer.OrdinalIgnoreCase);
    private List<PhotoItem> _photos = new();
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _previewCts;

    public MainViewModel()
    {
        Settings = AppSettings.Load();
        GroupsView = CollectionViewSource.GetDefaultView(Groups);
        GroupsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GroupViewModel.EventId)));
        GroupsView.Filter = o => o is GroupViewModel g && (!HideSingles || !g.IsSingle || g.HasRejects);
    }

    // ---------- Hooks supplied by the window (keeps dialogs out of the view model) ----------
    public Func<string?>? PickFolder { get; set; }
    public Func<string, string, string, bool>? Confirm { get; set; }
    public Action<string, string>? Alert { get; set; }
    public Func<AppSettings, AppSettings?>? EditSettings { get; set; }
    public Action? ShowAbout { get; set; }

    public AppSettings Settings { get; private set; }

    public ObservableCollection<GroupViewModel> Groups { get; } = new();
    public ICollectionView GroupsView { get; }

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
    [ObservableProperty] private BitmapSource? _previewImage;
    [ObservableProperty] private BitmapSource? _compareImage;
    [ObservableProperty] private bool _isPreviewLoading;
    [ObservableProperty] private bool _isCompareMode;
    [ObservableProperty] private bool _isZoomed;

    [ObservableProperty] private int _markedCount;
    [ObservableProperty] private string _markedSizeText = "0 B";
    [ObservableProperty] private int _groupCount;
    [ObservableProperty] private int _photoCount;
    [ObservableProperty] private int _reviewedCount;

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

    public string DeleteModeText => Settings.DeleteMode == DeleteMode.RecycleBin ? "Recycle Bin" : $"{RejectMover.DefaultFolderName} folder";

    // ================= Loading =================

    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        var folder = PickFolder?.Invoke();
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
        var decisions = _photoVms.ToDictionary(kv => kv.Key, kv => kv.Value.Decision, StringComparer.OrdinalIgnoreCase);
        if (!string.Equals(folder, FolderPath, StringComparison.OrdinalIgnoreCase)) decisions.Clear();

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
                PythonScriptPath = Path.Combine(AppContext.BaseDirectory, "python", "ftp_analyse.py"),
            };
            var result = await library.ScanAsync(folder, options, progress, cts.Token);
            if (cts.IsCancellationRequested) return;

            _photos = result.Photos.ToList();
            PythonStatus = result.PythonStatus;
            BuildGroups(result.Groups, result.Events, decisions);

            Settings.LastFolder = folder;
            Settings.Save();
            HasLibrary = true;
            StatusText = _photos.Count == 0 ? "NO PHOTOS FOUND" : "READY";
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
        var decisions = _photoVms.ToDictionary(kv => kv.Key, kv => kv.Value.Decision, StringComparer.OrdinalIgnoreCase);
        var (groups, events) = PhotoLibrary.Regroup(_photos, Settings.ToGroupingOptions());
        BuildGroups(groups, events, decisions);
    }

    private void BuildGroups(IReadOnlyList<PhotoGroup> groups, IReadOnlyList<PhotoEvent> events, IReadOnlyDictionary<string, Decision> decisions)
    {
        foreach (var vm in _photoVms.Values) vm.PropertyChanged -= OnPhotoPropertyChanged;
        _photoVms.Clear();
        _previews.Clear();
        SelectedGroup = null;
        Groups.Clear();

        var eventOf = events.SelectMany(e => e.Groups.Select(g => (g, e))).ToDictionary(x => x.g, x => x.e);
        foreach (var group in groups)
        {
            var photoVms = group.Photos.Select(p =>
            {
                var vm = new PhotoViewModel(p, _loader);
                if (decisions.TryGetValue(p.PrimaryPath, out var d)) vm.Decision = d;
                vm.PropertyChanged += OnPhotoPropertyChanged;
                _photoVms[p.PrimaryPath] = vm;
                return vm;
            }).ToList();
            Groups.Add(new GroupViewModel(group, eventOf[group], photoVms));
        }

        UpdateCounts();
        SelectedGroup = GroupsView.Cast<GroupViewModel>().FirstOrDefault();
    }

    private void OnPhotoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoViewModel.Decision)) UpdateCounts();
    }

    private void UpdateCounts()
    {
        var marked = _photoVms.Values.Where(p => p.IsReject).ToList();
        MarkedCount = marked.Count;
        MarkedSizeText = Format.Bytes(marked.Sum(p => p.Model.TotalBytes));
        var visible = GroupsView.Cast<GroupViewModel>().ToList();
        GroupCount = visible.Count;
        PhotoCount = _photoVms.Count;
        ReviewedCount = visible.Count(g => g.IsReviewed);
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

        // The filmstrip swaps its items after this runs and may clear its selection; put it back.
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(SelectedGroup, newValue) && newValue is not null
                && (SelectedPhoto is null || !newValue.Photos.Contains(SelectedPhoto)))
                SelectedPhoto = first;
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Refreshes the filtered list and makes sure something is still selected.</summary>
    private void RefreshGroups()
    {
        var keep = SelectedGroup;
        GroupsView.Refresh();
        var visible = GroupsView.Cast<GroupViewModel>().ToList();
        SelectedGroup = keep is not null && visible.Contains(keep) ? keep : visible.FirstOrDefault();
        UpdateCounts();
    }

    partial void OnSelectedPhotoChanged(PhotoViewModel? value) => _ = LoadPreviewsAsync();
    partial void OnComparePhotoChanged(PhotoViewModel? value) => _ = LoadPreviewsAsync();
    partial void OnIsCompareModeChanged(bool value) => _ = LoadPreviewsAsync();

    private async Task LoadPreviewsAsync()
    {
        _previewCts?.Cancel();
        var cts = _previewCts = new CancellationTokenSource();
        var main = SelectedPhoto;
        var compare = IsCompareMode ? ComparePhoto : null;

        PreviewImage = main is null ? null : _previews.Get(main.Model.PrimaryPath);
        CompareImage = compare is null ? null : _previews.Get(compare.Model.PrimaryPath);
        IsPreviewLoading = main is not null && PreviewImage is null;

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
        finally
        {
            if (ReferenceEquals(_previewCts, cts)) IsPreviewLoading = false;
        }
    }

    private async Task<BitmapSource?> LoadPreviewAsync(PhotoViewModel photo)
    {
        var path = photo.Model.PrimaryPath;
        if (_previews.Get(path) is { } cached) return cached;
        var bmp = await Task.Run(() => _loader.Load(path, PreviewSize));
        if (bmp is not null) _previews.Add(path, bmp);
        return bmp;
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
        var visible = GroupsView.Cast<GroupViewModel>().ToList();
        if (visible.Count == 0) return;
        int i = SelectedGroup is null ? -1 : visible.IndexOf(SelectedGroup);
        SelectedGroup = visible[Math.Clamp(i + delta, 0, visible.Count - 1)];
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
        photo.Decision = decision;
        if (decision != Decision.Undecided) MovePhoto(+1);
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
        foreach (var p in g.Photos) p.Decision = ReferenceEquals(p, keeper) ? Decision.Keep : Decision.Reject;
        UpdateCounts();
        MoveGroup(+1);
    }

    [RelayCommand]
    private void KeepAll()
    {
        if (SelectedGroup is not { } g) return;
        foreach (var p in g.Photos) p.Decision = Decision.Keep;
        UpdateCounts();
        MoveGroup(+1);
    }

    [RelayCommand]
    private void ResetGroup()
    {
        if (SelectedGroup is not { } g) return;
        foreach (var p in g.Photos) p.Decision = Decision.Undecided;
        UpdateCounts();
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

        var emptied = Groups.Count(g => g.AllRejected);
        var where = Settings.DeleteMode == DeleteMode.RecycleBin
            ? "They will go to the Recycle Bin, so you can restore them from there."
            : $"They will be moved into the \"{RejectMover.DefaultFolderName}\" folder inside {root}.";
        var warning = emptied > 0
            ? $"\n\nHeads up: in {emptied} group{(emptied == 1 ? "" : "s")} every photo is marked, so nothing from that moment will be left."
            : "";
        var companions = marked.Sum(p => p.Model.CompanionPaths.Count);
        var extra = companions > 0 ? $" (plus {companions} matching RAW / sidecar file{(companions == 1 ? "" : "s")})" : "";

        if (Confirm?.Invoke(
                $"Remove {marked.Count} photo{(marked.Count == 1 ? "" : "s")}?",
                $"{marked.Count} photo{(marked.Count == 1 ? "" : "s")}{extra}, {MarkedSizeText} in total.\n\n{where}{warning}",
                Settings.DeleteMode == DeleteMode.RecycleBin ? "Move to Recycle Bin" : "Move to folder") != true)
            return;

        IsBusy = true;
        ProgressIndeterminate = false;
        ProgressMax = marked.Count;
        ProgressValue = 0;
        StatusText = "REMOVING";
        var progress = new Progress<int>(n => { ProgressValue = n; StatusText = $"REMOVING {n}/{marked.Count}"; });

        // Stop showing images we're about to remove (file handles are not held, but this avoids flicker).
        _previews.Clear();

        var mode = Settings.DeleteMode;
        var outcome = await Task.Run(() => DeletionService.Remove(marked.Select(p => p.Model), mode, root, progress));

        var failed = new HashSet<string>(outcome.Failed, StringComparer.OrdinalIgnoreCase);
        var removedSet = marked.Where(p => !p.Model.AllPaths.Any(failed.Contains)).ToList();
        var current = SelectedGroup;

        foreach (var vm in removedSet)
        {
            vm.PropertyChanged -= OnPhotoPropertyChanged;
            _photoVms.Remove(vm.Model.PrimaryPath);
            _photos.Remove(vm.Model);
            _cache.Remove(vm.Model.PrimaryPath);
            foreach (var g in Groups.Where(g => g.Photos.Contains(vm)).ToList()) g.Remove(vm);
        }
        foreach (var g in Groups.Where(g => g.Photos.Count == 0).ToList()) Groups.Remove(g);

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
    private void ShowInExplorer()
    {
        if (SelectedPhoto is null) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{SelectedPhoto.Model.PrimaryPath}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenMap()
    {
        if (SelectedPhoto?.Model.Metadata.Location is not { } l) return;
        var lat = l.Latitude.ToString("0.000000", CultureInfo.InvariantCulture);
        var lon = l.Longitude.ToString("0.000000", CultureInfo.InvariantCulture);
        Process.Start(new ProcessStartInfo($"https://www.openstreetmap.org/?mlat={lat}&mlon={lon}#map=17/{lat}/{lon}") { UseShellExecute = true });
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        Settings.Theme = ThemeService.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        Settings.Save();
        ThemeService.Apply(Settings.Theme);
        OnPropertyChanged(nameof(ThemeButtonText));
    }

    public string ThemeButtonText => ThemeService.IsDark ? "Light mode" : "Dark mode";

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        var edited = EditSettings?.Invoke(Settings.Clone());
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
        if (themeChanged)
        {
            ThemeService.Apply(Settings.Theme);
            OnPropertyChanged(nameof(ThemeButtonText));
        }

        if (rescan && FolderPath is not null) await RescanAsync();
        else if (regroup) Regroup();
        else RefreshGroups();
    }

    [RelayCommand]
    private void About() => ShowAbout?.Invoke();

    public void OnClosing()
    {
        _scanCts?.Cancel();
        Settings.Save();
    }
}

/// <summary>Small most-recently-used cache of decoded previews.</summary>
internal sealed class PreviewCache
{
    private readonly int _capacity;
    private readonly LinkedList<(string key, BitmapSource image)> _items = new();
    private readonly object _lock = new();

    public PreviewCache(int capacity) => _capacity = capacity;

    public BitmapSource? Get(string key)
    {
        lock (_lock)
        {
            var node = _items.First;
            while (node is not null)
            {
                if (string.Equals(node.Value.key, key, StringComparison.OrdinalIgnoreCase))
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

    public void Add(string key, BitmapSource image)
    {
        lock (_lock)
        {
            _items.AddFirst((key, image));
            while (_items.Count > _capacity) _items.RemoveLast();
        }
    }

    public void Clear()
    {
        lock (_lock) _items.Clear();
    }
}
