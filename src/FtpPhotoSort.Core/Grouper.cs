namespace FtpPhotoSort.Core;

/// <summary>Tuning for how photos are grouped. All values are user-adjustable in Settings.</summary>
public sealed record GroupingOptions
{
    /// <summary>Frames this close together are treated as a burst (looser visual match allowed).</summary>
    public TimeSpan BurstGap { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Frames this close together need only a loose visual match.</summary>
    public TimeSpan NearGap { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Visually near-identical frames up to this far apart are still grouped.</summary>
    public TimeSpan MaxSimilarGap { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>Hash distance (0..64) for "near identical".</summary>
    public int StrictHashDistance { get; init; } = 10;
    /// <summary>Hash distance (0..64) for "similar framing".</summary>
    public int LooseHashDistance { get; init; } = 18;
    /// <summary>Photos with GPS further apart than this are never grouped.</summary>
    public double MaxSameSpotMetres { get; init; } = 100;
    /// <summary>A new event (shoot / outing) starts after this much time with no photos…</summary>
    public TimeSpan EventGap { get; init; } = TimeSpan.FromMinutes(90);
    /// <summary>…or when the location jumps further than this.</summary>
    public double EventDistanceMetres { get; init; } = 1000;
    /// <summary>A new photo is compared with this many of the latest photos in the current group.</summary>
    public int CompareWithLast { get; init; } = 3;

    /// <summary>
    /// Builds options from a single 1..10 "how similar must photos be" slider.
    /// 1 = only near-duplicates, 10 = group anything with similar framing.
    /// </summary>
    public static GroupingOptions FromSensitivity(int sensitivity, int burstSeconds = 2, int maxGapMinutes = 10)
    {
        sensitivity = Math.Clamp(sensitivity, 1, 10);
        return new GroupingOptions
        {
            StrictHashDistance = 4 + sensitivity,          // 5..14
            LooseHashDistance = 8 + (int)(sensitivity * 1.7), // 9..25
            BurstGap = TimeSpan.FromSeconds(Math.Max(0, burstSeconds)),
            MaxSimilarGap = TimeSpan.FromMinutes(Math.Max(1, maxGapMinutes)),
        };
    }
}

/// <summary>Groups photos into near-duplicate sets and events.</summary>
public static class Grouper
{
    public static IReadOnlyList<PhotoGroup> Group(IEnumerable<PhotoItem> photos, GroupingOptions options)
    {
        var sorted = photos
            .OrderBy(p => p.SortTime)
            .ThenBy(p => p.PrimaryPath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var groups = new List<PhotoGroup>();
        var current = new List<PhotoItem>();
        int id = 1;

        foreach (var photo in sorted)
        {
            if (current.Count > 0)
            {
                bool linked = current
                    .Skip(Math.Max(0, current.Count - options.CompareWithLast))
                    .Any(prev => AreSimilar(prev, photo, options));

                if (!linked)
                {
                    groups.Add(new PhotoGroup(id++, current));
                    current = new List<PhotoItem>();
                }
            }
            current.Add(photo);
        }
        if (current.Count > 0) groups.Add(new PhotoGroup(id, current));

        foreach (var g in groups) QualityScorer.Score(g);
        return groups;
    }

    /// <summary>Decides whether two photos show the same moment.</summary>
    public static bool AreSimilar(PhotoItem a, PhotoItem b, GroupingOptions o)
    {
        // Different places are never the same moment.
        if (a.Metadata.Location is { } la && b.Metadata.Location is { } lb && la.DistanceTo(lb) > o.MaxSameSpotMetres)
            return false;

        bool timesTrusted = a.HasCaptureTime && b.HasCaptureTime;
        var gap = (b.SortTime - a.SortTime).Duration();

        if (a.Analysis is null || b.Analysis is null)
        {
            // Couldn't decode one of them: fall back to time alone, but only for a tight burst.
            return timesTrusted && gap <= o.BurstGap;
        }

        int distance = ImageAnalyser.HammingDistance(a.Analysis.DHash, b.Analysis.DHash);

        if (!timesTrusted)
        {
            // File times are unreliable (copies, edits), so rely on how the pictures look.
            return distance <= o.StrictHashDistance;
        }

        if (gap <= o.BurstGap && distance <= o.LooseHashDistance + 6) return true;
        if (gap <= o.NearGap && distance <= o.LooseHashDistance) return true;
        if (gap <= o.MaxSimilarGap && distance <= o.StrictHashDistance) return true;
        return false;
    }

    /// <summary>Splits a time-ordered list of groups into events (shoots / outings).</summary>
    public static IReadOnlyList<PhotoEvent> SplitIntoEvents(IReadOnlyList<PhotoGroup> groups, GroupingOptions options)
    {
        var events = new List<PhotoEvent>();
        var current = new List<PhotoGroup>();
        int id = 1;
        PhotoGroup? previous = null;
        GeoPoint? lastLocation = null;

        foreach (var group in groups)
        {
            if (previous is not null)
            {
                bool timeBreak = group.Start - previous.End > options.EventGap;
                bool placeBreak = lastLocation is { } l && group.Location is { } g && l.DistanceTo(g) > options.EventDistanceMetres;
                if (timeBreak || placeBreak)
                {
                    events.Add(new PhotoEvent(id++, current));
                    current = new List<PhotoGroup>();
                    lastLocation = null;
                }
            }
            current.Add(group);
            previous = group;
            lastLocation = group.Location ?? lastLocation;
        }
        if (current.Count > 0) events.Add(new PhotoEvent(id, current));
        return events;
    }
}
