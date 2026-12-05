namespace Fm27AiAssistant.Core.Models;

public enum DirectActionVerdict
{
    Applied,
    AppliedButUnconfirmed,
    NotApplied
}

public sealed record DirectActionObservation
{
    public bool Submitted { get; init; }
    public bool DialogChanged { get; init; }
    public bool FlowStateChanged { get; init; }
    public bool ExpectedSignalObserved { get; init; }
}

/// <summary>
/// Classifies a direct write tool (respond_dialog, respond_inbox_message) after it clicked a native
/// control. A click that produced no observable change within the wait window is reported as
/// applied-but-unconfirmed instead of being treated as a failure.
/// </summary>
public static class DirectActionVerification
{
    public static DirectActionVerdict Classify(DirectActionObservation? observation)
    {
        if (observation is null || !observation.Submitted) return DirectActionVerdict.NotApplied;
        return observation.DialogChanged || observation.FlowStateChanged || observation.ExpectedSignalObserved
            ? DirectActionVerdict.Applied
            : DirectActionVerdict.AppliedButUnconfirmed;
    }

    public static string Describe(DirectActionVerdict verdict) => verdict switch
    {
        DirectActionVerdict.Applied => "applied",
        DirectActionVerdict.AppliedButUnconfirmed => "appliedButUnconfirmed",
        _ => "notApplied"
    };
}
