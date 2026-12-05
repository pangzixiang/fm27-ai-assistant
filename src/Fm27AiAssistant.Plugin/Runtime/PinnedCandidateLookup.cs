using FM.UI;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Rows pinned by search_players (GameStateReader's SquadRowPaths, fm27ai.g*.playerSearch.verified.* and
/// fm27ai.market.rowN) so a search candidate stays readable and openable even when FM27 cannot produce a
/// full player profile for it (free agents and other external players).
/// </summary>
internal static class PinnedCandidateLookup
{
    private const string MarketRowPrefix = "fm27ai.market.row";
    private const int MaxMarketRows = 200;

    /// <summary>Binding path of the row pinned for <paramref name="playerId"/>, or null when nothing is pinned.</summary>
    internal static string? FindPinnedPathOnMainThread(int playerId, ref bool bound)
    {
        if (playerId <= 0) return null;
        if (GameStateReader.VerifiedSquadPersonPath(playerId, ref bound) is { } verified) return verified;

        var searchRow = $"fm27ai.g{GameStateReader.PullGen}.playerSearch.verified.{playerId}";
        if (MatchesPlayerId(searchRow, playerId, ref bound)) return searchRow;

        for (var i = 0; i < MaxMarketRows; i++)
        {
            var marketRow = $"{MarketRowPrefix}{i}";
            if (MatchesPlayerId(marketRow, playerId, ref bound)) return marketRow;
        }
        return null;
    }

    /// <summary>Readable row fields of a pinned search candidate, or null when no pinned row can be read.</summary>
    internal static PlayerSearchResultEntry? ReadPinnedRowOnMainThread(int playerId, ref bool bound)
    {
        var path = FindPinnedPathOnMainThread(playerId, ref bound);
        return path is null ? null : NativeClubAndTransfers.ReadMarketPlayer(path, ref bound);
    }

    /// <summary>Opens the pinned row's player card through FM27's EmbeddedDataClickedEvent.</summary>
    internal static bool TryOpenPinnedProfileOnMainThread(int playerId)
    {
        try
        {
            if (BindingAccess.Events is not { } events) return false;
            var bound = false;
            if (FindPinnedPathOnMainThread(playerId, ref bound) is not { } path) return false;
            var value = BindingAccess.TryGetValue(path);
            if (value is null || value.Get()?.TryCast<PersonReference>() is null) return false;
            events.SendEvent(new EmbeddedDataClickedEvent { Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(value) });
            return true;
        }
        catch { return false; }
    }

    private static bool MatchesPlayerId(string path, int playerId, ref bool bound)
    {
        // Probing fm27ai.market.rowN must stay read-only: never bind a row node that does not exist.
        if (BindingAccess.TryGetValue(path) is null) return false;
        return int.TryParse(BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound), out var id) && id == playerId;
    }
}