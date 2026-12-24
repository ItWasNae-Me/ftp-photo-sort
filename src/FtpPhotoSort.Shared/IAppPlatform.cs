using FtpPhotoSort.Core;

namespace FtpPhotoSort.Shared;

/// <summary>
/// Everything that differs between Windows and Linux. A new feature that needs the operating system goes here,
/// so neither app builds until both support it.
/// </summary>
public interface IAppPlatform
{
    IPhotoLoader Loader { get; }

    /// <summary>What this system calls its recycle bin, as used in a sentence: "They will go to the …".</summary>
    string TrashName { get; }

    /// <summary>Moves one file to the recycle bin. Throws IOException or UnauthorizedAccessException if it can't. Must never delete permanently.</summary>
    void MoveToTrash(string path);

    /// <summary>Opens the file manager with the file selected.</summary>
    void ShowInFileManager(string path);

    void OpenUrl(string url);

    bool IsDark { get; }
    void ApplyTheme(ThemeMode mode);

    /// <summary>Runs something on the UI thread once pending layout and binding work is done.</summary>
    void RunWhenIdle(Action action);
}

public interface IPhotoLoader : IImageLoader
{
    /// <summary>
    /// Decodes at most <paramref name="maxSide"/> pixels on the long edge (every pixel by default), upright and in sRGB.
    /// Returns null if the photo can't be decoded. Called from background threads.
    /// </summary>
    LoadedImage? Load(string path, int maxSide = int.MaxValue);

    /// <summary>Copies part of a decoded photo as 32-bit BGRA. Used by the smoke test.</summary>
    byte[] ReadPixels(LoadedImage image, int x, int y, int width, int height);
}

/// <summary>A decoded photo, possibly smaller than the original, with the original's upright size.</summary>
/// <param name="Bitmap">The UI toolkit's own bitmap, ready to draw.</param>
public sealed record LoadedImage(object Bitmap, int PixelWidth, int PixelHeight, int FullWidth, int FullHeight)
{
    public bool IsFullSize => PixelWidth >= FullWidth && PixelHeight >= FullHeight;
}
