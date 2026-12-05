namespace Fm27AiAssistant.Core.Models;

/// <summary>
/// Identity of a native FM27 modal dialog: title, body/type and the ordered visible button labels.
/// Two reads describe the same dialog only when all three parts match.
/// </summary>
public sealed record DialogIdentity
{
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public IReadOnlyList<string> Buttons { get; init; } = Array.Empty<string>();

    public string Key => string.Join("|", Title, Body, string.Join("~", Buttons));

    public bool Matches(DialogIdentity? other) =>
        other is not null &&
        string.Equals(Title, other.Title, StringComparison.Ordinal) &&
        string.Equals(Body, other.Body, StringComparison.Ordinal) &&
        Buttons.Count == other.Buttons.Count &&
        Buttons.SequenceEqual(other.Buttons, StringComparer.Ordinal);

    public static DialogIdentity From(ActiveDialogSnapshot? snapshot) =>
        snapshot is not { IsOpen: true }
            ? Empty
            : new DialogIdentity
            {
                Title = snapshot.Title ?? string.Empty,
                Body = snapshot.Body ?? string.Empty,
                Buttons = snapshot.Buttons?.ToArray() ?? Array.Empty<string>()
            };

    public static DialogIdentity Empty { get; } = new();
}

public enum DialogTransition
{
    Closed,
    ReopenedSame,
    ReplacedByOther,
    StillOpen
}

public static class DialogTransitionClassifier
{
    public const int DefaultReopenThreshold = 2;

    /// <summary>
    /// Classifies what happened to a dialog after one of its buttons was pressed.
    /// <paramref name="observations"/> are the post-press reads in order; null means no dialog was open.
    /// A dialog that disappeared and came back with the same identity is reported as <see cref="DialogTransition.ReopenedSame"/>,
    /// which a single post-press read cannot distinguish from <see cref="DialogTransition.StillOpen"/>.
    /// </summary>
    public static DialogTransition Classify(DialogIdentity before, IReadOnlyList<DialogIdentity?>? observations)
    {
        if (before is null) throw new ArgumentNullException(nameof(before));
        if (observations is null || observations.Count == 0) return DialogTransition.StillOpen;

        var sawClosed = false;
        foreach (var observation in observations)
        {
            if (observation is null)
            {
                sawClosed = true;
                continue;
            }

            if (!observation.Matches(before)) return DialogTransition.ReplacedByOther;
            if (sawClosed) return DialogTransition.ReopenedSame;
        }

        return observations[observations.Count - 1] is null ? DialogTransition.Closed : DialogTransition.StillOpen;
    }
}

/// <summary>
/// Counts how often the same dialog identity came back after being answered, so the caller can stop a
/// reopen loop instead of pressing the same button forever.
/// </summary>
public sealed class DialogReopenTracker
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    public DialogReopenTracker(int threshold = DialogTransitionClassifier.DefaultReopenThreshold)
    {
        Threshold = Math.Max(1, threshold);
    }

    public int Threshold { get; }

    public int Record(DialogIdentity identity, DialogTransition transition)
    {
        if (identity is null) return 0;
        if (transition is DialogTransition.Closed or DialogTransition.ReplacedByOther)
        {
            _counts.Remove(identity.Key);
            return 0;
        }

        var count = _counts.TryGetValue(identity.Key, out var previous) ? previous + 1 : 1;
        _counts[identity.Key] = count;
        return count;
    }

    public bool RequiresInGameAction(int reopenCount) => reopenCount >= Threshold;

    public void Reset() => _counts.Clear();
}
