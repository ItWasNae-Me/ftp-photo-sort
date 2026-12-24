using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

public sealed partial class GroupViewModel : ObservableObject
{
    public GroupViewModel(PhotoGroup model, PhotoEvent photoEvent, IEnumerable<PhotoViewModel> photos)
    {
        Model = model;
        Photos = new ObservableCollection<PhotoViewModel>(photos);
        EventId = photoEvent.Id;
        EventTitle = DescribeEvent(photoEvent);
        foreach (var p in Photos) p.PropertyChanged += OnPhotoChanged;
        UpdateBest();
    }

    public PhotoGroup Model { get; }
    public ObservableCollection<PhotoViewModel> Photos { get; }

    /// <summary>Used to group the list into events (shoots / outings).</summary>
    public int EventId { get; }
    public string EventTitle { get; }

    /// <summary>True for the first listed group of each event, which carries the event's heading.</summary>
    [ObservableProperty] private bool _startsEvent;

    public PhotoViewModel? Best => Photos.FirstOrDefault(p => p.IsBest) ?? Photos.FirstOrDefault();

    public int Count => Photos.Count;
    public bool IsSingle => Photos.Count == 1;
    public string CountText => Photos.Count == 1 ? "1 PHOTO" : $"{Photos.Count} PHOTOS";

    public string TimeText
    {
        get
        {
            if (Photos.Count == 0) return "";
            var start = Photos.Min(p => p.Model.SortTime);
            var end = Photos.Max(p => p.Model.SortTime);
            var span = end - start;
            var startText = start.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
            if (span < TimeSpan.FromSeconds(1)) return startText;
            return span < TimeSpan.FromMinutes(1)
                ? $"{startText}  ·  {span.TotalSeconds:0.#}s burst"
                : $"{startText} – {end.ToString("HH:mm", CultureInfo.CurrentCulture)}";
        }
    }

    public int RejectCount => Photos.Count(p => p.IsReject);
    public int KeepCount => Photos.Count(p => p.IsKeep);
    public bool IsReviewed => Photos.All(p => p.Decision != Decision.Undecided);
    public bool HasRejects => RejectCount > 0;
    public bool AllRejected => Photos.Count > 0 && Photos.All(p => p.IsReject);
    public string RejectText => $"-{RejectCount}";

    public void UpdateBest()
    {
        foreach (var p in Photos) p.IsBest = ReferenceEquals(p.Model, Model.Best) && Photos.Count > 1;
        OnPropertyChanged(nameof(Best));
    }

    public void Remove(PhotoViewModel photo)
    {
        photo.PropertyChanged -= OnPhotoChanged;
        Photos.Remove(photo);
        RaiseSummary();
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsSingle));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(Best));
    }

    private void OnPhotoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoViewModel.Decision)) RaiseSummary();
    }

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(RejectCount));
        OnPropertyChanged(nameof(KeepCount));
        OnPropertyChanged(nameof(IsReviewed));
        OnPropertyChanged(nameof(HasRejects));
        OnPropertyChanged(nameof(AllRejected));
        OnPropertyChanged(nameof(RejectText));
    }

    private static string DescribeEvent(PhotoEvent e)
    {
        var start = e.Start;
        var end = e.End;
        var date = start.Date == end.Date
            ? start.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture)
            : $"{start.ToString("d MMM", CultureInfo.CurrentCulture)} – {end.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}";
        var time = $"{start:HH:mm}";
        var where = e.Location is { } l ? $"  ·  {l.Latitude:0.00}, {l.Longitude:0.00}" : "";
        return $"{date}  ·  {time}{where}  ·  {e.PhotoCount} photos";
    }
}
