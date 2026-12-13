using FM.Match;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>Holds the first playable frame of an MCP-started match until the client takes over.</summary>
internal static class KickoffPauseGuard
{
    private sealed record Handoff(string SaveBranch, long Deadline)
    {
        public long PauseSentAt { get; set; }
        public int PauseAttempts { get; set; }
        public bool Held { get; set; }
    }

    // All entry points run on Unity's main thread.
    private static Handoff? _handoff;

    internal static void Arm(GameSnapshot header)
    {
        if (header.Save.IsLoaded && !IsHeld(header))
            _handoff = new Handoff(header.Save.SaveBranchKey, Environment.TickCount64 + 180_000);
    }

    internal static bool IsArmed => _handoff is not null;

    internal static void Clear() => _handoff = null;

    internal static bool IsPending(GameSnapshot header) =>
        _handoff is { Held: false } handoff && handoff.SaveBranch == header.Save.SaveBranchKey;

    internal static bool IsHeld(GameSnapshot header) =>
        _handoff is { Held: true } handoff && handoff.SaveBranch == header.Save.SaveBranchKey &&
        header.Match.IsDuringMatch && header.Match.IsPaused;

    internal static void Sample(GameSnapshot header, FMMatchUIComponent? ui, bool blocked)
    {
        if (_handoff is not { } handoff) return;
        var now = Environment.TickCount64;
        if ((header.Save.IsLoaded && handoff.SaveBranch != header.Save.SaveBranchKey) ||
            (!handoff.Held && now >= handoff.Deadline))
        {
            Clear();
            return;
        }

        if (!header.Match.IsDuringMatch)
        {
            if (handoff.Held || handoff.PauseAttempts > 0) Clear();
            return;
        }

        var period = header.Match.Period;
        if (!string.IsNullOrWhiteSpace(period) &&
            !period.Contains("KickOff", StringComparison.OrdinalIgnoreCase) &&
            !period.Contains("FirstHalf", StringComparison.OrdinalIgnoreCase))
        {
            Clear();
            return;
        }

        // During WarmUp the play flag can change even though the live controls are not
        // mounted. Do not expend the pause attempts until the real FirstHalf is bound.
        if (blocked || !header.Save.IsLoaded || !period.Contains("FirstHalf", StringComparison.OrdinalIgnoreCase)) return;
        var playing = GameMatchPlayback.TryReadIsPlaying(ui);
        if (handoff.Held)
        {
            if (playing == true) Clear(); // A manual or tool resume takes ownership.
            return;
        }

        if (handoff.PauseAttempts > 0 && playing == false)
        {
            handoff.Held = true;
            AssistantDiagnostics.Record("match.kickoff-paused", $"minute={header.Match.Minute}");
            return;
        }

        if (playing != true || (handoff.PauseAttempts > 0 && now - handoff.PauseSentAt < 1_500))
            return;
        if (handoff.PauseAttempts >= 2)
        {
            Clear();
            return;
        }
        if (!NativeMatchDayFlow.TryPauseAtKickoffOnMainThread()) return;
        ++handoff.PauseAttempts;
        handoff.PauseSentAt = now;
    }
}
