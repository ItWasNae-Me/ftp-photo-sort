using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

/// <summary>What the smoke test needs from each app's own window.</summary>
public interface ISmokeHost
{
    /// <summary>Waits, then lets pending layout and drawing finish.</summary>
    Task Settle(int ms);

    /// <summary>Saves the main window's contents as a PNG.</summary>
    void Screenshot(string path);

    /// <summary>Draws a zoomed pane at 100% display scaling and returns its 32-bit BGRA pixels.</summary>
    byte[] DrawZoomed(LoadedImage photo, ZoomPoint center, int width, int height);

    string DescribeBrandFont();

    /// <summary>True if HEIC, WebP and RAW depend on extras the user installs, so a missing one is not a fault in the app.</summary>
    bool CodecsAreOptional { get; }
}

/// <summary>
/// FtpPhotoSort --screenshots &lt;photo folder&gt; &lt;output folder&gt; [check photos folder]
/// Drives the real app: light and dark screenshots, then checks on the photos from tools/make_check_photos.py.
/// CI runs this same test on Windows and on Linux, so the two can't drift apart.
/// </summary>
public sealed class SmokeTest(IAppPlatform platform, ISmokeHost host, MainViewModel vm)
{
    // The same patches as PATCHES in tools/make_check_photos.py.
    private static readonly (int R, int G, int B)[] Patches = { (200, 60, 50), (60, 180, 70), (40, 80, 200) };

    /// <summary>Marks go to a throwaway file, not the user's own.</summary>
    public static MainViewModel CreateViewModel(IAppPlatform platform) =>
        new(platform, new DecisionStore(Path.Combine(Path.GetTempPath(), $"ftp-shots-{Guid.NewGuid():N}.json")));

    /// <summary>Returns the exit code. Writes summary.txt, or error.txt if something is wrong.</summary>
    public async Task<int> RunAsync(string photos, string output, string? checks)
    {
        try
        {
            File.WriteAllText(Path.Combine(output, "summary.txt"), await RunStepsAsync(photos, output, checks));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(output, "error.txt"), ex.ToString());
            return 1;
        }
    }

    private async Task<string> RunStepsAsync(string photos, string output, string? checks)
    {
        await host.Settle(1000);
        host.Screenshot(Path.Combine(output, "1-welcome-light.png"));

        await vm.ScanAsync(photos);
        Require(vm.HasLibrary && vm.PhotoCount > 0, $"no photos loaded from {photos}: {vm.StatusText}");
        await host.Settle(3000);
        host.Screenshot(Path.Combine(output, "2-groups-light.png"));
        var singles = Singles();

        vm.ApplyTheme(ThemeMode.Dark);
        await host.Settle(1500);
        host.Screenshot(Path.Combine(output, "3-groups-dark.png"));

        vm.KeepBestRejectRestCommand.Execute(null);
        vm.IsCompareMode = true;
        await host.Settle(3000);
        host.Screenshot(Path.Combine(output, "4-compare-dark.png"));

        vm.ApplyTheme(ThemeMode.Light);
        await host.Settle(1500);
        host.Screenshot(Path.Combine(output, "5-compare-light.png"));

        var results = "";
        if (checks is not null)
        {
            results = " checks: " + string.Join("; ",
                singles,
                Colours(Path.Combine(checks, "colour")),
                Formats(Path.Combine(checks, "formats")),
                Zoom(Path.Combine(checks, "zoom")),
                await MarksAsync(photos, Path.Combine(output, "marks", "decisions.json")),
                await RemoveAsync(photos));

            // Two 24-megapixel photos side by side at 100%, looking at the same spot.
            vm.IsCompareMode = false;
            await vm.ScanAsync(Path.Combine(checks, "zoom"));
            vm.IsCompareMode = true;
            vm.NextPhotoCommand.Execute(null);
            vm.ZoomCenter = new ZoomPoint(0.52, 0.5);
            vm.IsZoomed = true;
            await host.Settle(6000);
            host.Screenshot(Path.Combine(output, "6-zoom-light.png"));
            Require(vm.PreviewImage is { IsFullSize: true } && vm.CompareImage is { IsFullSize: true } && vm.ZoomText == "100%",
                $"Compare is not at 100%: {vm.ZoomText}");
        }
        return $"photos={vm.PhotoCount} groups={vm.GroupCount} marked={vm.MarkedCount} fonts={host.DescribeBrandFont()}{results}";
    }

    /// <summary>Every photo found is listed, and any that are filtered out are accounted for on screen.</summary>
    private string Singles()
    {
        int Listed() => vm.VisibleGroups.Sum(g => g.Count);
        bool before = vm.HideSingles;
        try
        {
            vm.HideSingles = false;
            Require(Listed() == vm.PhotoCount && vm.HiddenText == "", $"{vm.PhotoCount} photos found but {Listed()} listed");
            vm.HideSingles = true;
            int hidden = vm.PhotoCount - Listed();
            Require(hidden > 0 && vm.HiddenText.StartsWith($"{hidden} ", StringComparison.Ordinal), $"{hidden} photos hidden but the list says \"{vm.HiddenText}\"");
            return $"singles ok, {hidden} can be hidden";
        }
        finally
        {
            vm.HideSingles = before;
        }
    }

    /// <summary>Every file shows the same three colours once its colour space is taken into account, at any decode size.</summary>
    private string Colours(string folder)
    {
        var files = Directory.GetFiles(folder);
        Require(files.Length >= 5, $"expected the colour samples in {folder}");
        int worst = 0;
        foreach (var file in files)
        foreach (var maxSide in new[] { int.MaxValue, 300 })
        {
            var image = platform.Loader.Load(file, maxSide);
            Require(image is not null, $"{file} did not load");
            int w = image!.PixelWidth;
            Require(Math.Max(w, image.PixelHeight) == Math.Min(900, maxSide), $"{file} decoded at the wrong size");
            worst = Math.Max(worst, ComparePatches(image, file, tolerance: 5));
        }
        return $"colours ok, {files.Length} files, off by at most {worst}";
    }

    /// <summary>Every kind of file opens upright at its full size with the right colours.</summary>
    private string Formats(string folder)
    {
        var files = Directory.GetFiles(folder);
        Require(files.Length >= 10, $"expected the sample formats in {folder}");
        var opened = new List<string>();
        var missing = new List<string>();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var image = platform.Loader.Load(file);
            if (image is null)
            {
                Require(host.CodecsAreOptional, $"{name} did not load");
                missing.Add(name);
                continue;
            }
            Require(platform.Loader.LoadGray(file, 300) is { Width: 300 }, $"{name} could not be analysed");
            Require(image.FullWidth is > 880 and <= 900 && image.IsFullSize, $"{name} is {image.FullWidth} x {image.FullHeight}, not 900 x 300");
            ComparePatches(image, file, tolerance: name.StartsWith("developed", StringComparison.Ordinal) ? 60 : 8);
            opened.Add(name);
        }
        return $"formats ok, {opened.Count} opened" + (missing.Count > 0 ? $", no codec here for {string.Join(", ", missing)}" : "");
    }

    /// <summary>Checks the middle of each colour patch and returns the largest difference.</summary>
    private int ComparePatches(LoadedImage image, string file, int tolerance)
    {
        int worst = 0, w = image.PixelWidth;
        for (int i = 0; i < Patches.Length; i++)
        {
            var px = platform.Loader.ReadPixels(image, w * (2 * i + 1) / 6, image.PixelHeight / 2, 1, 1);
            var (r, g, b) = Patches[i];
            int off = new[] { Math.Abs(px[2] - r), Math.Abs(px[1] - g), Math.Abs(px[0] - b) }.Max();
            worst = Math.Max(worst, off);
            Require(off <= tolerance, $"{Path.GetFileName(file)} at {w}px, patch {i}: expected {r},{g},{b} but got {px[2]},{px[1]},{px[0]}");
        }
        return worst;
    }

    /// <summary>At 100% the pane shows the photo's own pixels, one for one.</summary>
    private string Zoom(string folder)
    {
        var sideways = platform.Loader.Load(Path.Combine(folder, "sideways.jpg"), 2560);
        Require(sideways is { FullWidth: 4000, FullHeight: 6000, IsFullSize: false }, "sideways preview has the wrong size");

        var full = platform.Loader.Load(Path.Combine(folder, "IMG_0001.jpg"))!;
        Require(full is { FullWidth: 6000, FullHeight: 4000, IsFullSize: true }, "full-size photo was scaled down");

        const int w = 400, h = 300;
        var actual = host.DrawZoomed(full, ZoomPoint.Middle, w, h);
        var expected = platform.Loader.ReadPixels(full, 3000 - w / 2, 2000 - h / 2, w, h);
        int worst = 0;
        for (int i = 0; i < actual.Length; i++)
            if (i % 4 != 3) worst = Math.Max(worst, Math.Abs(actual[i] - expected[i]));
        Require(worst <= 1, $"100% zoom differs from the photo by up to {worst}");
        return "100% zoom is pixel for pixel";
    }

    /// <summary>Marks come back in a new session, and Undo takes back a whole group.</summary>
    private async Task<string> MarksAsync(string photos, string storeFile)
    {
        var first = new MainViewModel(platform, new DecisionStore(storeFile));
        await first.ScanAsync(photos);
        var group = first.SelectedGroup!;
        first.KeepBestRejectRestCommand.Execute(null);
        int marked = first.MarkedCount;
        Require(marked == group.Count - 1 && marked > 0, $"expected {group.Count - 1} marked but got {marked}");
        first.KeepBestRejectRestCommand.Execute(null);
        Require(first.MarkedCount > marked, "the second group was not marked");
        first.UndoCommand.Execute(null);
        Require(first.MarkedCount == marked, "Undo did not take back exactly one group");
        Require(first.OnClosing(), "marks were not saved");

        var second = new MainViewModel(platform, new DecisionStore(storeFile));
        await second.ScanAsync(photos);
        Require(second.MarkedCount == marked, $"{marked} marked before closing but {second.MarkedCount} after reopening");
        Require(second.StatusText.StartsWith("RESTORED", StringComparison.Ordinal), $"unexpected status {second.StatusText}");
        Require(second.SelectedGroup is { IsReviewed: false }, "did not carry on from the first undecided group");
        return $"marks ok, {marked} restored";
    }

    /// <summary>"Remove marked" moves the rejected files, and only those, to the recycle bin.</summary>
    private async Task<string> RemoveAsync(string photos)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"ftp-remove-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var file in Directory.GetFiles(photos)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            int before = Directory.GetFiles(folder).Length;

            var remover = CreateViewModel(platform);
            remover.Settings.DeleteMode = DeleteMode.RecycleBin;
            string? problem = null;
            remover.Confirm = (_, _, _) => Task.FromResult(true);
            remover.Alert = (title, message) => problem = $"{title}: {message}";
            await remover.ScanAsync(folder);
            remover.KeepBestRejectRestCommand.Execute(null);
            var files = remover.VisibleGroups.SelectMany(g => g.Photos).Where(p => p.IsReject).SelectMany(p => p.Model.AllPaths).ToList();
            Require(files.Count > 0, "nothing was marked for removal");

            await remover.DeleteMarkedCommand.ExecuteAsync(null);
            Require(problem is null, problem ?? "");
            Require(!files.Any(File.Exists), "rejected files are still there");
            Require(Directory.GetFiles(folder).Length == before - files.Count, "a file that wasn't rejected was removed");
            Require(remover.MarkedCount == 0, "removed photos are still marked");
            return $"remove ok, {files.Count} to the {platform.TrashName}";
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
