namespace Fm27AiAssistant.Core.Models;

public static class MatchSubstitutionCounts
{
    public static (int? Remaining, int? Used) Read(int? nativeRemaining, int? allowed, int? stoppages, int? observedUsed)
    {
        if (allowed is not { } total || total < 0)
            return (nativeRemaining, null);

        // A zero effective allowance can result from exhausted stoppages even when unused players remain.
        if (nativeRemaining == 0 && stoppages == 0)
        {
            if (observedUsed is > 0 && observedUsed <= total)
                return (total - observedUsed, observedUsed);
            return (null, null);
        }

        if (nativeRemaining is { } remaining && remaining >= 0 && remaining <= total)
            return (remaining, total - remaining);
        return (null, null);
    }
}
