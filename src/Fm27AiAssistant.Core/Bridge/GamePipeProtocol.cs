using System.Buffers.Binary;
using System.Text.Json;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Bridge;

public enum GamePipeOperation
{
    Header = 1,
    Snapshot,
    Player,
    PlayerById,
    Schedule,
    Execute,
    Readback,
    TacticDetail,
    SetPieces,
    SetPieceTakers,
    Penalties,
    Captains,
    TrainingWeekStyles,
    CoachAssignments,
    MentoringGroups,
    PlayerTraits,
    OppositionInstructions,
    Navigate,
    // v2.0.0 autonomous operations
    GameFlowState,
    InboxList,
    InboxMessage,
    ActiveConversation,
    MatchDayFlow,
    SquadRegistration,
    ShirtNumbers,
    SaveList,
    SearchPlayers,
    SearchStaff,
    TransferOffers,
    ContractNegotiation,
    StaffResponsibilities,
    BoardAndVision,
    CaptureScreenshot,
    UiDiagnosticsProbe,
    IgePanelState,
    JobCentre,
    WaitForMatchEvent,
    MatchEvents,
    DevelopmentSquad,
    LineupSnapshot,
    OpponentIntel,
    ScreenSnapshot,
    LeagueTable,
    ClubConfidence,
    MatchView,
    TeamView,
    CompetitionTables,
    CareerProfile
}

public sealed record GamePipeRequest(GamePipeOperation Operation, string? Query = null, int Number = 0,
    ActionStep? Step = null, string? SaveBranchKey = null, string? MatchFingerprint = null, string? MatchId = null, ScreenSnapshotRequest? Screen = null, bool Passive = false);

public sealed record GamePipeResponse(JsonElement? Data = null, string? Error = null);

public sealed record GamePipeSchedule(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary,
    PostMatchReportSnapshot? LastMatch);

public static class GamePipeProtocol
{
    private const int MaxFrameBytes = 8 * 1024 * 1024;

    internal static string ObserverPipe(string pipeName) => pipeName + "-observer";

    internal static bool IsObservation(GamePipeOperation operation) =>
        operation is GamePipeOperation.Header or GamePipeOperation.GameFlowState or GamePipeOperation.MatchDayFlow or GamePipeOperation.ScreenSnapshot
            or GamePipeOperation.MatchEvents or GamePipeOperation.MatchView;

    public static string LifetimePipe(string pipeName) => pipeName + ".lifetime";

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > MaxFrameBytes) throw new InvalidDataException("FM27 pipe frame is too large.");
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header.AsMemory(), cancellationToken);
        await stream.WriteAsync(bytes.AsMemory(), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        await ReadExactAsync(stream, header, cancellationToken);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxFrameBytes) throw new InvalidDataException("Invalid FM27 pipe frame length.");
        var bytes = new byte[length];
        await ReadExactAsync(stream, bytes, cancellationToken);
        return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException("Empty FM27 pipe message.");
    }

    private static async Task ReadExactAsync(Stream stream, Memory<byte> remaining, CancellationToken cancellationToken)
    {
        while (!remaining.IsEmpty)
        {
            var count = await stream.ReadAsync(remaining, cancellationToken);
            if (count == 0) throw new EndOfStreamException("FM27 pipe closed before the response was complete.");
            remaining = remaining[count..];
        }
    }
}
