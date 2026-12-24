namespace FtpPhotoSort.Core;

/// <summary>Undo history for marks. One step is one user action, which may have marked a whole group.</summary>
public sealed class DecisionHistory
{
    /// <summary>What a photo was marked as before the action.</summary>
    public readonly record struct Change(string Path, Decision Before);

    private readonly Stack<IReadOnlyList<Change>> _steps = new();

    public bool CanUndo => _steps.Count > 0;

    public void Record(IReadOnlyList<Change> changes)
    {
        if (changes.Count > 0) _steps.Push(changes);
    }

    /// <summary>
    /// Takes back the latest action that still affects a photo in the library.
    /// Photos for which <paramref name="exists"/> is false (already removed) are skipped.
    /// </summary>
    public IReadOnlyList<Change> Undo(Func<string, bool> exists)
    {
        while (_steps.TryPop(out var step))
        {
            var live = step.Where(c => exists(c.Path)).ToList();
            if (live.Count > 0) return live;
        }
        return Array.Empty<Change>();
    }

    public void Clear() => _steps.Clear();
}
