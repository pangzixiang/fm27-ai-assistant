using System.Text.Json;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.39 (Hermes issues 6e71a54dd9 / 08f5a3201f): the post-goal
/// 「确认战术调整」 / "Confirm Tactical Changes" dialog semantics (primary keeps pending subs and
/// tactical tweaks, secondary discards them) and the in-match set_mentality overlay fallback.
/// </summary>
public sealed class V139InMatchMentalityAndDialogTests
{
    private static ActiveDialogSnapshot Dialog(string title, string body, string? primary = "是", string? secondary = "否")
    {
        var buttons = new List<string>();
        if (primary is not null) buttons.Add(primary);
        if (secondary is not null) buttons.Add(secondary);
        return new ActiveDialogSnapshot
        {
            IsOpen = true,
            Title = title,
            Body = body,
            PrimaryLabel = primary,
            SecondaryLabel = secondary,
            CancelLabel = secondary,
            Buttons = buttons
        };
    }

    private static ActiveDialogSnapshot ChineseDialog() =>
        Dialog("确认战术调整", "在这个进球后照常进行战术变化");

    private static ActiveDialogSnapshot EnglishDialog() =>
        Dialog("Confirm Tactical Changes", "Do you still want to make these tactical changes after this goal?", "Yes", "No");

    [Theory]
    [InlineData("确认战术调整", "任意正文", true)]
    [InlineData("确认微调", "", true)]
    [InlineData("Confirm Tactical Changes", "", true)]
    [InlineData("confirm tactics", "", true)]
    [InlineData("进球", "在这个进球后照常进行战术变化", true)]
    [InlineData("", "照常进行战术变化", true)]
    [InlineData("Goal", "Do you want to make tactical changes after this goal?", true)]
    [InlineData("Goal", "Proceed with your tactical changes?", true)]
    [InlineData("Goal", "Do you STILL WANT TO MAKE THESE TACTICAL CHANGES?", true)]
    [InlineData("确认转会", "确认完成该笔转会", false)]
    [InlineData("Transfer Confirmation", "Confirm the transfer", false)]
    [InlineData("", "", false)]
    [InlineData(null, null, false)]
    public void IsConfirmTacticalChangesDialog_MatchesTitleOrBody(string? title, string? body, bool expected)
    {
        Assert.Equal(expected, MatchDialogRules.IsConfirmTacticalChangesDialog(title, body));
        Assert.Equal(expected, MatchDialogRules.IsConfirmTacticalChangesDialog(Dialog(title ?? string.Empty, body ?? string.Empty)));
    }

    [Fact]
    public void IsConfirmTacticalChangesDialog_NullDialog_IsFalse()
    {
        Assert.False(MatchDialogRules.IsConfirmTacticalChangesDialog((ActiveDialogSnapshot?)null));
    }

    [Fact]
    public void BuildActionGuidance_ConfirmDialog_ExplainsPrimaryKeepsSecondaryDiscards()
    {
        var guidance = MatchDialogRules.BuildActionGuidance(ChineseDialog());
        Assert.Equal(MatchDialogRules.ConfirmTacticalChangesGuidance, guidance);
        Assert.Contains("primary", guidance);
        Assert.Contains("保留", guidance);
        Assert.Contains("secondary", guidance);
        Assert.Contains("丢弃", guidance);
        Assert.Equal(guidance, MatchDialogRules.BuildActionGuidance("确认战术调整", string.Empty));
        Assert.Equal(guidance, MatchDialogRules.BuildActionGuidance(EnglishDialog()));
    }

    [Fact]
    public void BuildActionGuidance_OrdinaryDialog_IsNull()
    {
        Assert.Null(MatchDialogRules.BuildActionGuidance(Dialog("确认转会", "确认完成该笔转会")));
        Assert.Null(MatchDialogRules.BuildActionGuidance((ActiveDialogSnapshot?)null));
        Assert.Null(MatchDialogRules.BuildActionGuidance("确认转会", "确认完成该笔转会"));
        Assert.Null(MatchDialogRules.BuildActionGuidance(null, null));
    }

    [Theory]
    [InlineData("primary", null, ConfirmTacticalChangesChoice.KeptPendingChanges)]
    [InlineData("PRIMARY", null, ConfirmTacticalChangesChoice.KeptPendingChanges)]
    [InlineData("secondary", null, ConfirmTacticalChangesChoice.DiscardedPendingChanges)]
    [InlineData("cancel", null, ConfirmTacticalChangesChoice.DiscardedPendingChanges)]
    [InlineData("tertiary", null, ConfirmTacticalChangesChoice.Unknown)]
    [InlineData(null, null, ConfirmTacticalChangesChoice.Unknown)]
    [InlineData(null, "是", ConfirmTacticalChangesChoice.KeptPendingChanges)]
    [InlineData(null, "Yes", ConfirmTacticalChangesChoice.KeptPendingChanges)]
    [InlineData(null, "否", ConfirmTacticalChangesChoice.DiscardedPendingChanges)]
    [InlineData(null, "No", ConfirmTacticalChangesChoice.DiscardedPendingChanges)]
    [InlineData(null, "也许", ConfirmTacticalChangesChoice.Unknown)]
    public void ClassifyChoice_UsesActionOrButtonLabel(string? action, string? buttonLabel, ConfirmTacticalChangesChoice expected)
    {
        Assert.Equal(expected, MatchDialogRules.ClassifyConfirmTacticalChangesChoice(action, buttonLabel, ChineseDialog()));
    }

    [Fact]
    public void ClassifyChoice_UsesDialogLabels()
    {
        var dialog = Dialog("Confirm Tactical Changes", "tactical changes after this goal", "Proceed", "Discard");
        Assert.Equal(ConfirmTacticalChangesChoice.KeptPendingChanges,
            MatchDialogRules.ClassifyConfirmTacticalChangesChoice(null, "Proceed", dialog));
        Assert.Equal(ConfirmTacticalChangesChoice.DiscardedPendingChanges,
            MatchDialogRules.ClassifyConfirmTacticalChangesChoice(null, "Discard", dialog));
        Assert.Equal(ConfirmTacticalChangesChoice.Unknown,
            MatchDialogRules.ClassifyConfirmTacticalChangesChoice(null, "Something else", dialog));
    }

    [Fact]
    public void ClassifyChoice_ExplicitButtonLabelWinsOverAction()
    {
        Assert.Equal(ConfirmTacticalChangesChoice.DiscardedPendingChanges,
            MatchDialogRules.ClassifyConfirmTacticalChangesChoice("primary", "否", ChineseDialog()));
    }

    [Fact]
    public void FormatOutcomeNote_KeptAndDiscarded_AreUnmistakable()
    {
        Assert.Equal(MatchDialogRules.KeptOutcomeNote,
            MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote("primary", null, ChineseDialog()));
        Assert.Equal(MatchDialogRules.DiscardedOutcomeNote,
            MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote("secondary", null, ChineseDialog()));
        Assert.Equal(MatchDialogRules.DiscardedOutcomeNote,
            MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote(null, "No", EnglishDialog()));
        Assert.Contains("已保留待生效", MatchDialogRules.KeptOutcomeNote);
        Assert.Contains("已取消并丢弃", MatchDialogRules.DiscardedOutcomeNote);
    }

    [Fact]
    public void FormatOutcomeNote_UnknownOrOtherDialog_IsEmpty()
    {
        Assert.Equal(string.Empty,
            MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote("tertiary", null, ChineseDialog()));
        Assert.Equal(string.Empty,
            MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote("primary", null, Dialog("确认转会", "确认完成该笔转会")));
        Assert.Equal(string.Empty,
            MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote("primary", null, null));
    }

    [Fact]
    public void ActiveDialogSnapshot_ActionGuidance_RoundTripsThroughJson()
    {
        var dialog = ChineseDialog() with { ActionGuidance = MatchDialogRules.BuildActionGuidance(ChineseDialog()) };
        var json = JsonSerializer.Serialize(dialog);
        Assert.Contains("ActionGuidance", json);

        var restored = JsonSerializer.Deserialize<ActiveDialogSnapshot>(json);
        Assert.NotNull(restored);
        Assert.Equal(MatchDialogRules.ConfirmTacticalChangesGuidance, restored!.ActionGuidance);
        Assert.Equal("确认战术调整", restored.Title);

        var plain = JsonSerializer.Deserialize<ActiveDialogSnapshot>(
            JsonSerializer.Serialize(Dialog("确认转会", "确认完成该笔转会")));
        Assert.NotNull(plain);
        Assert.Null(plain!.ActionGuidance);
    }
}
