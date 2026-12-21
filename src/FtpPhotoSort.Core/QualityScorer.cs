namespace FtpPhotoSort.Core;

/// <summary>
/// Ranks photos within a group so the app can suggest a keeper.
/// Scores are relative to the group: what matters is which frame is sharpest / best exposed
/// compared with its siblings, not an absolute number.
/// </summary>
public static class QualityScorer
{
    public static void Score(PhotoGroup group)
    {
        var photos = group.Photos;
        if (photos.Count == 0) return;

        // Only use the helper's high-resolution sharpness when every photo in the group has it,
        // otherwise the numbers aren't comparable.
        bool useExtended = photos.All(p => p.Extended?.Sharpness is not null);
        double maxSharp = photos.Max(p => SharpnessOf(p, useExtended));
        double maxPixels = photos.Max(p => (double)p.Metadata.Width * p.Metadata.Height);
        double maxFaceSharp = photos.Max(p => p.Extended?.FaceSharpness ?? 0);

        var raw = new double[photos.Count];
        for (int i = 0; i < photos.Count; i++)
        {
            var p = photos[i];
            var a = p.Analysis;

            double sharp = maxSharp > 0 ? SharpnessOf(p, useExtended) / maxSharp : 0.5;

            double exposure = 1.0;
            if (a is not null)
            {
                var penalty = a.HighlightClip * 3 + a.ShadowClip * 1.5;
                // Very dark or very bright frames are usually the misfires in a burst.
                if (a.MeanLuma < 35) penalty += (35 - a.MeanLuma) / 70;
                if (a.MeanLuma > 225) penalty += (a.MeanLuma - 225) / 60;
                exposure = Math.Clamp(1 - penalty, 0, 1);
            }

            double resolution = maxPixels > 0 ? p.Metadata.Width * (double)p.Metadata.Height / maxPixels : 1;

            double score = 0.65 * sharp + 0.25 * exposure + 0.10 * resolution;

            if (p.Extended is { Faces: > 0 } ext)
            {
                double eyes = (double)ext.FacesWithOpenEyes / ext.Faces;
                double faceSharp = maxFaceSharp > 0 && ext.FaceSharpness is { } fs ? Math.Log(1 + fs) / Math.Log(1 + maxFaceSharp) : sharp;
                // With people in shot, open eyes and a sharp face matter more than overall sharpness.
                score = 0.35 * score + 0.35 * faceSharp + 0.30 * eyes;
            }

            raw[i] = score;
        }

        double min = raw.Min(), max = raw.Max();
        for (int i = 0; i < photos.Count; i++)
            photos[i].QualityScore = max - min < 1e-9 ? 1 : (raw[i] - min) / (max - min);

        int best = Array.IndexOf(raw, max);
        group.Best = photos[best];
    }

    /// <summary>Log-scaled so one very noisy frame doesn't dwarf the rest.</summary>
    private static double SharpnessOf(PhotoItem p, bool useExtended)
    {
        var s = (useExtended ? p.Extended?.Sharpness : null) ?? p.Analysis?.Sharpness ?? 0;
        return Math.Log(1 + Math.Max(0, s));
    }
}
