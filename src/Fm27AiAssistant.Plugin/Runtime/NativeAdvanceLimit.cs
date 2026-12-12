using FM.GamePlugin;
using FM.UI;

namespace Fm27AiAssistant.Plugin.Runtime;

// One native Continue can process multiple calendar days without returning to the UI.
internal sealed class NativeAdvanceLimit(DateOnly deadline) : IDisposable
{
    private static NativeAdvanceLimit? active;
    private readonly long expires = Environment.TickCount64 + 45_000;
    public bool BreakRequested { get; private set; }

    public void Arm()
    {
        if (!BreakRequested) Volatile.Write(ref active, this);
    }

    public void Dispose() => Interlocked.CompareExchange(ref active, null, this);

    internal static void TickOnMainThread()
    {
        if (Volatile.Read(ref active) is not { } current) return;
        try { current.Observe(); }
        catch (Exception ex)
        {
            current.Dispose();
            AssistantDiagnostics.Failure("advance.date-limit", ex);
        }
    }

    private void Observe()
    {
        if (Environment.TickCount64 > expires) { Dispose(); return; }
        var a = BindingAccess.ParsePackedDate(BindingAccess.TryGetValue("game.CurrentGameDate")?.AsString());
        var b = BindingAccess.ParsePackedDate(BindingAccess.TryGetValue("game.CurrentGameDay")?.AsString());
        var date = a?.Day ?? b?.Day;
        if (date is null) return;
        var day = DateOnly.FromDateTime(b?.Day > date ? b.Value.Day : date.Value);
        if (day < deadline || !NativeGameFlow.IsProcessingOnMainThread()) return;
        if (BindingAccess.Interop is not { } interop || GameReference.Instance is not { } game) return;
        if (Interlocked.CompareExchange(ref active, null, this) != this) return;
        BreakRequested = true;
        interop.SendEvent((uint)InteropEventIDs.EventFmxBreakIntoProcessing, game, null!);
        AssistantDiagnostics.Record("advance.break", $"day={day:yyyy-MM-dd} deadline={deadline:yyyy-MM-dd}");
    }
}
