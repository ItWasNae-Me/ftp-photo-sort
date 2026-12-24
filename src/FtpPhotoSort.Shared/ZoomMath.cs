namespace FtpPhotoSort.Shared;

/// <summary>A spot on a photo, as a fraction of its width and height (0..1 each way).</summary>
public readonly record struct ZoomPoint(double X, double Y)
{
    public static readonly ZoomPoint Middle = new(0.5, 0.5);
}

public readonly record struct ZoomRect(double X, double Y, double Width, double Height);

/// <summary>Where a photo sits in a pane, fitted or at 100% (one photo pixel per screen pixel).</summary>
public static class ZoomMath
{
    /// <summary>The whole photo relative to the pane; larger than the pane when zoomed. Null if there is nothing to draw.</summary>
    public static ZoomRect? ImageRect(LoadedImage? image, double paneWidth, double paneHeight, bool zoomed, ZoomPoint center, double scaleX, double scaleY)
    {
        if (image is not { } s || paneWidth <= 0 || paneHeight <= 0) return null;
        if (!zoomed)
        {
            double scale = Math.Min(paneWidth / s.FullWidth, paneHeight / s.FullHeight);
            double fw = s.FullWidth * scale, fh = s.FullHeight * scale;
            return new ZoomRect((paneWidth - fw) / 2, (paneHeight - fh) / 2, fw, fh);
        }

        double w = s.FullWidth / scaleX, h = s.FullHeight / scaleY;
        return new ZoomRect(Offset(center.X, w, paneWidth, scaleX), Offset(center.Y, h, paneHeight, scaleY), w, h);
    }

    private static double Offset(double center, double size, double pane, double dpiScale)
    {
        double offset = size <= pane ? (pane - size) / 2 : Math.Clamp(pane / 2 - center * size, pane - size, 0);
        return Math.Round(offset * dpiScale) / dpiScale; // whole screen pixels, otherwise 100% would look soft
    }

    /// <summary>The new centre after dragging the photo by (dx, dy), kept within the photo.</summary>
    public static ZoomPoint Pan(ZoomPoint center, ZoomRect rect, double dx, double dy, double paneWidth, double paneHeight)
    {
        return new ZoomPoint(Clamp(center.X, dx, rect.Width, paneWidth), Clamp(center.Y, dy, rect.Height, paneHeight));

        static double Clamp(double center, double delta, double size, double pane)
        {
            if (size <= pane) return center;
            double half = pane / 2 / size;
            return Math.Clamp(Math.Clamp(center, half, 1 - half) - delta / size, half, 1 - half);
        }
    }

    /// <summary>The spot on the photo under a click.</summary>
    public static ZoomPoint SpotAt(ZoomRect rect, double x, double y) =>
        new(Math.Clamp((x - rect.X) / rect.Width, 0, 1), Math.Clamp((y - rect.Y) / rect.Height, 0, 1));
}
