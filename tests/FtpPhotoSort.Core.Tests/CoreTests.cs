using FtpPhotoSort.Core;

namespace FtpPhotoSort.Core.Tests;

internal static class Make
{
    /// <summary>A synthetic scene: a gradient with a bright square at (cx, cy), optionally blurred.</summary>
    public static GrayImage Scene(int cx, int cy, bool blurred = false, int size = 128, int seed = 1, bool reverse = false)
    {
        var px = new byte[size * size];
        var rng = new Random(seed);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int gx = reverse ? size - 1 - x : x;
            int v = (gx * 255 / size + y * 64 / size) / 2;
            if (Math.Abs(x - cx) < size / 6 && Math.Abs(y - cy) < size / 6) v = 230;
            // fine texture: stripes make the sharp/blurred difference measurable
            if (((x / 2) + (y / 2)) % 2 == 0) v = Math.Min(255, v + 25);
            px[y * size + x] = (byte)Math.Clamp(v + rng.Next(-2, 3), 0, 255);
        }
        var img = new GrayImage(size, size, px);
        return blurred ? Blur(img, 3) : img;
    }

    public static GrayImage Blur(GrayImage src, int radius)
    {
        var dst = new byte[src.Pixels.Length];
        for (int y = 0; y < src.Height; y++)
        for (int x = 0; x < src.Width; x++)
        {
            int sum = 0, n = 0;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= src.Width || yy >= src.Height) continue;
                sum += src[xx, yy];
                n++;
            }
            dst[y * src.Width + x] = (byte)(sum / n);
        }
        return new GrayImage(src.Width, src.Height, dst);
    }

    public static PhotoItem Photo(string name, DateTime? time, GrayImage? image, GeoPoint? location = null, int w = 6000, int h = 4000)
    {
        var p = new PhotoItem($"C:/photos/{name}.jpg", Array.Empty<string>(), 1000, new DateTime(2026, 1, 1))
        {
            Metadata = new PhotoMetadata { CaptureTime = time, Location = location, Width = w, Height = h },
            Analysis = image is null ? null : ImageAnalyser.Analyse(image),
        };
        return p;
    }
}

public class ImageAnalyserTests
{
    [Fact]
    public void IdenticalImagesHaveZeroDistance()
    {
        var a = ImageAnalyser.DifferenceHash(Make.Scene(40, 40));
        var b = ImageAnalyser.DifferenceHash(Make.Scene(40, 40, seed: 2));
        Assert.True(ImageAnalyser.HammingDistance(a, b) <= 3);
    }

    [Fact]
    public void DifferentCompositionsAreFarApart()
    {
        var a = ImageAnalyser.DifferenceHash(Make.Scene(30, 30));
        var b = ImageAnalyser.DifferenceHash(Make.Scene(100, 100));
        Assert.True(ImageAnalyser.HammingDistance(a, b) > 10);
    }

    [Fact]
    public void SharpImageScoresHigherThanBlurred()
    {
        var sharp = ImageAnalyser.LaplacianVariance(Make.Scene(64, 64));
        var blurred = ImageAnalyser.LaplacianVariance(Make.Scene(64, 64, blurred: true));
        Assert.True(sharp > blurred * 4, $"sharp {sharp} vs blurred {blurred}");
    }

    [Fact]
    public void HammingDistanceCountsBits()
    {
        Assert.Equal(0, ImageAnalyser.HammingDistance(0xFF, 0xFF));
        Assert.Equal(64, ImageAnalyser.HammingDistance(0, ulong.MaxValue));
        Assert.Equal(3, ImageAnalyser.HammingDistance(0b1011, 0));
    }
}

public class GrouperTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 12, 0, 0);
    private static readonly GroupingOptions Options = new();

    [Fact]
    public void BurstOfSimilarFramesIsOneGroup()
    {
        var photos = Enumerable.Range(0, 5)
            .Select(i => Make.Photo($"b{i}", T0.AddSeconds(i * 0.5), Make.Scene(40 + i, 40, blurred: i != 2, seed: i)))
            .ToList();
        var groups = Grouper.Group(photos, Options);
        Assert.Single(groups);
        Assert.Equal("b2.jpg", groups[0].Best!.FileName); // the only sharp frame
    }

    [Fact]
    public void DifferentScenesSplit()
    {
        var photos = new[]
        {
            Make.Photo("a1", T0, Make.Scene(30, 30)),
            Make.Photo("a2", T0.AddSeconds(5), Make.Scene(31, 30, seed: 3)),
            Make.Photo("b1", T0.AddSeconds(40), Make.Scene(100, 100, reverse: true)),
        };
        var groups = Grouper.Group(photos, Options);
        Assert.Equal(2, groups.Count);
        Assert.Equal(2, groups[0].Photos.Count);
    }

    [Fact]
    public void SameSceneHoursApartSplits()
    {
        var photos = new[]
        {
            Make.Photo("a", T0, Make.Scene(30, 30)),
            Make.Photo("b", T0.AddHours(3), Make.Scene(30, 30)),
        };
        Assert.Equal(2, Grouper.Group(photos, Options).Count);
    }

    [Fact]
    public void DistantLocationsNeverGroup()
    {
        var here = new GeoPoint(55.9533, -3.1883);
        var there = new GeoPoint(55.9600, -3.1883); // ~750 m north
        var photos = new[]
        {
            Make.Photo("a", T0, Make.Scene(30, 30), here),
            Make.Photo("b", T0.AddSeconds(1), Make.Scene(30, 30), there),
        };
        Assert.Equal(2, Grouper.Group(photos, Options).Count);
    }

    [Fact]
    public void WithoutCaptureTimesOnlyNearDuplicatesGroup()
    {
        var photos = new[]
        {
            Make.Photo("a", null, Make.Scene(30, 30)),
            Make.Photo("b", null, Make.Scene(30, 30, seed: 9)),
            Make.Photo("c", null, Make.Scene(100, 100)),
        };
        var groups = Grouper.Group(photos, Options);
        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void UndecodableFramesGroupOnlyInTightBursts()
    {
        var photos = new[]
        {
            Make.Photo("a", T0, null),
            Make.Photo("b", T0.AddSeconds(1), null),
            Make.Photo("c", T0.AddSeconds(30), null),
        };
        var groups = Grouper.Group(photos, Options);
        Assert.Equal(new[] { 2, 1 }, groups.Select(g => g.Photos.Count));
    }

    [Fact]
    public void EventsSplitOnLongGaps()
    {
        var photos = new[]
        {
            Make.Photo("a", T0, Make.Scene(30, 30)),
            Make.Photo("b", T0.AddMinutes(20), Make.Scene(100, 100)),
            Make.Photo("c", T0.AddHours(5), Make.Scene(60, 60)),
        };
        var groups = Grouper.Group(photos, Options);
        var events = Grouper.SplitIntoEvents(groups, Options);
        Assert.Equal(2, events.Count);
        Assert.Equal(2, events[0].Groups.Count);
    }

    [Fact]
    public void SensitivityWidensThresholds()
    {
        var strict = GroupingOptions.FromSensitivity(1);
        var loose = GroupingOptions.FromSensitivity(10);
        Assert.True(loose.StrictHashDistance > strict.StrictHashDistance);
        Assert.True(loose.LooseHashDistance > strict.LooseHashDistance);
    }
}

public class QualityScorerTests
{
    [Fact]
    public void OpenEyesBeatClosedEyesWhenFacesPresent()
    {
        var t = new DateTime(2026, 6, 1, 12, 0, 0);
        var a = Make.Photo("closed", t, Make.Scene(40, 40));
        var b = Make.Photo("open", t.AddSeconds(1), Make.Scene(40, 40, seed: 4));
        a.Extended = new ExtendedAnalysis { Faces = 2, FacesWithOpenEyes = 0, FaceSharpness = 100, Sharpness = 500 };
        b.Extended = new ExtendedAnalysis { Faces = 2, FacesWithOpenEyes = 2, FaceSharpness = 100, Sharpness = 480 };
        var g = new PhotoGroup(1, new[] { a, b });
        QualityScorer.Score(g);
        Assert.Same(b, g.Best);
    }

    [Fact]
    public void BlownOutFrameLoses()
    {
        var t = new DateTime(2026, 6, 1, 12, 0, 0);
        var white = new GrayImage(64, 64, Enumerable.Repeat((byte)255, 64 * 64).ToArray());
        var a = Make.Photo("white", t, white);
        var b = Make.Photo("normal", t, Make.Scene(30, 30, size: 64));
        var g = new PhotoGroup(1, new[] { a, b });
        QualityScorer.Score(g);
        Assert.Same(b, g.Best);
    }
}

public class FileScannerTests
{
    [Fact]
    public void PairsRawJpegAndSidecar()
    {
        var files = new[]
        {
            "C:/p/IMG_0001.CR3", "C:/p/IMG_0001.JPG", "C:/p/IMG_0001.xmp",
            "C:/p/IMG_0002.NEF",
            "C:/p/orphan.xmp",
        };
        var items = FileScanner.Pair(files, stat: _ => (10, new DateTime(2026, 1, 1)));
        Assert.Equal(2, items.Count);
        var first = items.Single(i => i.FileName.StartsWith("IMG_0001"));
        Assert.Equal("C:/p/IMG_0001.JPG", first.PrimaryPath);
        Assert.Equal(2, first.CompanionPaths.Count);
        Assert.Equal(30, first.TotalBytes);
        Assert.Equal("C:/p/IMG_0002.NEF", items.Single(i => i.FileName.StartsWith("IMG_0002")).PrimaryPath);
    }

    [Fact]
    public void ScanSkipsRejectFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "ftp-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, RejectMover.DefaultFolderName));
            File.WriteAllBytes(Path.Combine(root, "keep.jpg"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(root, RejectMover.DefaultFolderName, "gone.jpg"), new byte[] { 1 });
            var items = FileScanner.Scan(root, recursive: true);
            Assert.Single(items);
            Assert.Equal("keep.jpg", items[0].FileName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RejectMoverKeepsCompanionsTogether()
    {
        var root = Path.Combine(Path.GetTempPath(), "ftp-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "day1"));
            var jpg = Path.Combine(root, "day1", "a.jpg");
            var raw = Path.Combine(root, "day1", "a.cr3");
            File.WriteAllBytes(jpg, new byte[] { 1 });
            File.WriteAllBytes(raw, new byte[] { 1 });
            var item = new PhotoItem(jpg, new[] { raw }, 2, DateTime.Now);
            var rejectRoot = Path.Combine(root, RejectMover.DefaultFolderName);
            Assert.Empty(RejectMover.Move(item, root, rejectRoot));
            Assert.True(File.Exists(Path.Combine(rejectRoot, "day1", "a.jpg")));
            Assert.True(File.Exists(Path.Combine(rejectRoot, "day1", "a.cr3")));
            Assert.False(File.Exists(jpg));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void GeoDistanceIsSane()
    {
        var edinburgh = new GeoPoint(55.9533, -3.1883);
        var glasgow = new GeoPoint(55.8642, -4.2518);
        var km = edinburgh.DistanceTo(glasgow) / 1000;
        Assert.InRange(km, 65, 70);
    }
}

public class PythonAnalyserTests
{
    /// <summary>Runs the real helper when Python + OpenCV are available on this machine; otherwise passes trivially.</summary>
    [Fact]
    public async Task HelperReportsSharpnessAndErrors()
    {
        var script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../python/ftp_analyse.py"));
        var (python, _) = await PythonAnalyser.CreateAsync(script, null);
        if (python is null) return;

        var image = Path.Combine(Path.GetTempPath(), $"ftp-{Guid.NewGuid():N}.png");
        // Plain 64x48 grey PNG.
        File.WriteAllBytes(image, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAEAAAAAwCAAAAACEICPDAAAAKUlEQVR4nO3MoQEAAAjDMOByTueIGUTqm97KmvAHAAAAAAAAAAAAb4EDbSgA4D0s6rkAAAAASUVORK5CYII="));
        try
        {
            var results = await python.AnalyseAsync(new[] { image, image + ".missing" }, null, CancellationToken.None);
            Assert.True(results.ContainsKey(image));
            Assert.False(results.ContainsKey(image + ".missing"));
        }
        finally
        {
            File.Delete(image);
        }
    }
}

public sealed class DecisionTests : IDisposable
{
    private static readonly DateTime Taken = new(2026, 7, 12, 10, 15, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ftp-marks-" + Guid.NewGuid().ToString("N"));
    private string File1 => Path.Combine(_dir, "decisions.json");

    public DecisionTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DecisionStore Open()
    {
        var store = new DecisionStore(File1);
        Assert.True(store.Sync());
        return store;
    }

    [Fact]
    public void MarksSurviveARestart()
    {
        var a = Make.Photo("a", Taken, null);
        var b = Make.Photo("b", Taken, null);
        var store = Open();
        store.Set(a, Decision.Keep);
        store.Set(b, Decision.Reject);
        Assert.True(store.Sync());

        var next = Open();
        Assert.Equal(Decision.Keep, next.Get(a));
        Assert.Equal(Decision.Reject, next.Get(b));

        next.Set(b, Decision.Undecided);
        next.Sync();
        Assert.Equal(Decision.Undecided, Open().Get(b));
    }

    [Fact]
    public void ADifferentPhotoWithTheSameNameIsNotMarked()
    {
        var store = Open();
        store.Set(Make.Photo("DSC_0001", Taken, null), Decision.Reject);
        Assert.Equal(Decision.Undecided, store.Get(Make.Photo("DSC_0001", Taken.AddDays(1), null)));
        Assert.Equal(Decision.Undecided, store.Get(Make.Photo("DSC_0001", null, null)));

        // Without a capture time, the file must be unchanged.
        store.Set(Make.Photo("scan", null, null), Decision.Reject);
        Assert.Equal(Decision.Reject, store.Get(Make.Photo("scan", null, null)));
        var replaced = new PhotoItem("C:/photos/scan.jpg", Array.Empty<string>(), 999, new DateTime(2026, 1, 1));
        Assert.Equal(Decision.Undecided, store.Get(replaced));
    }

    [Fact]
    public void TwoWindowsDoNotLoseEachOthersMarks()
    {
        var a = Make.Photo("a", Taken, null);
        var b = Make.Photo("b", Taken, null);
        DecisionStore one = Open(), two = Open();
        one.Set(a, Decision.Keep);
        two.Set(b, Decision.Reject);
        Assert.True(one.Sync());
        Assert.True(two.Sync());

        var next = Open();
        Assert.Equal(Decision.Keep, next.Get(a));
        Assert.Equal(Decision.Reject, next.Get(b));
    }

    [Fact]
    public void ADamagedFileIsPutAsideAndANewerOneIsLeftAlone()
    {
        File.WriteAllText(File1, "{ not json");
        var store = Open();
        store.Set(Make.Photo("a", Taken, null), Decision.Keep);
        Assert.True(store.Sync());
        Assert.Equal("{ not json", File.ReadAllText(File1 + ".damaged"));

        const string newer = "{\"Version\":99,\"Entries\":{}}";
        File.WriteAllText(File1, newer);
        store.Set(Make.Photo("b", Taken, null), Decision.Keep);
        Assert.False(store.Sync());
        Assert.Equal(newer, File.ReadAllText(File1));
        Assert.Equal(Decision.Keep, store.Get(Make.Photo("b", Taken, null)));
    }

    [Fact]
    public void UndoTakesBackWholeActionsAndSkipsRemovedPhotos()
    {
        var history = new DecisionHistory();
        history.Record(new DecisionHistory.Change[] { new("a", Decision.Undecided), new("b", Decision.Keep) });
        history.Record(new DecisionHistory.Change[] { new("gone", Decision.Undecided) });
        history.Record(Array.Empty<DecisionHistory.Change>());

        var undone = history.Undo(p => p != "gone");
        Assert.Equal(new DecisionHistory.Change[] { new("a", Decision.Undecided), new("b", Decision.Keep) }, undone);
        Assert.False(history.CanUndo);
        Assert.Empty(history.Undo(_ => true));
    }
}

public class ColourProfileTests
{
    [Theory]
    // Adobe RGB values and the sRGB they stand for (BGR order in memory).
    [InlineData(255, 255, 255, 255, 255, 255)]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(128, 128, 128, 128, 128, 128)]
    [InlineData(219, 0, 0, 255, 0, 0)]
    public void AdobeRgbBecomesSrgb(byte r, byte g, byte b, int er, int eg, int eb)
    {
        var px = new byte[] { b, g, r, 255 };
        ColourProfiles.AdobeRgbToSrgb(px, 1, 1);
        Assert.InRange(px[2], er - 2, er + 2);
        Assert.InRange(px[1], eg - 2, eg + 2);
        Assert.InRange(px[0], eb - 2, eb + 2);
    }

    [Fact]
    public void SpotsAdobeRgbThatIsOnlyMentionedInExif()
    {
        // An 8x8 JPEG whose EXIF interoperability index is "R03", with no ICC profile.
        const string jpeg = "/9j/4AAQSkZJRgABAQAAAQABAAD/4QBeRXhpZgAATU0AKgAAAAgAAgEPAAIAAAACUwAAAIdpAAQAAAABAAAAJgAAAAAAAaAFAAQAAAABAAAAOAAAAAAAAgABAAIAAAAEUjAzAAACAAcAAAAEMDEwMAAAAAD/2wBDABsSFBcUERsXFhceHBsgKEIrKCUlKFE6PTBCYFVlZF9VXVtqeJmBanGQc1tdhbWGkJ6jq62rZ4C8ybqmx5moq6T/2wBDARweHigjKE4rK06kbl1upKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKT/wAARCAAIAAgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwCvRRRXOeof/9k=";
        var path = Path.Combine(Path.GetTempPath(), $"ftp-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(path, Convert.FromBase64String(jpeg));
        try
        {
            Assert.True(ColourProfiles.IsUntaggedAdobeRgb(path));
            Assert.False(ColourProfiles.IsUntaggedAdobeRgb(path + ".missing.jpg"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
