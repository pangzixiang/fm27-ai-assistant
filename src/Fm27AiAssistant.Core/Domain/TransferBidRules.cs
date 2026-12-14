namespace Fm27AiAssistant.Core.Domain;

public static class TransferBidRules
{
    public const string EditorNote = "Transfer or loan editor. Check the original proposal and transfer activity. Do not submit a bid as a conversation reply.";

    public static bool IsEditorMarker(string? name) =>
        name is "Text_TotalCostValue" or "transfer-offer-button" or "loan-offer-button";

    private static readonly string[] Send = ["开价", "提出报价", "Make Offer", "Make an Offer"];
    private static readonly string[] Exit = ["退出会谈", "Exit Talks", "Leave Talks"];

    // The offer form reuses the player-chat cash stepper. Keep the raw button (including
    // duplicates) rather than converting it to an index in a formatted conversation.
    public static T? SelectButton<T>(IEnumerable<(T Button, string Text, bool Enabled)> visible,
        bool editorOpen, bool exit = false) where T : class
    {
        if (!exit && !editorOpen) return null;
        var labels = exit ? Exit : Send;
        T? match = null;
        foreach (var (button, text, enabled) in visible)
        {
            if (!enabled || !labels.Contains(text.Trim(), StringComparer.OrdinalIgnoreCase)) continue;
            if (match is not null) return null;
            match = button;
        }
        return match;
    }
}
