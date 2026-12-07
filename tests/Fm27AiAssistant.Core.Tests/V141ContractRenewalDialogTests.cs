using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.41 (Hermes issue 6b7325a059): FM27 raises the native
/// 「开始合同协商？」 / "Enter Contract Negotiations?" modal confirmation when a renewal is started
/// without having spoken to the player's agent. start_renewal must auto-confirm it and verify the panel.
/// </summary>
public sealed class V141ContractRenewalDialogTests
{
    private static ActiveDialogSnapshot Dialog(string title, string body, params string[] buttons) => new()
    {
        IsOpen = true,
        Title = title,
        Body = body,
        PrimaryLabel = buttons.Length > 0 ? buttons[0] : null,
        SecondaryLabel = buttons.Length > 1 ? buttons[1] : null,
        CancelLabel = buttons.Length > 1 ? buttons[1] : null,
        Buttons = buttons.ToList()
    };

    private static ActiveDialogSnapshot ChineseConfirmDialog() =>
        Dialog("开始合同协商？",
            "你即将在未和球员经纪人沟通的情况下开始与球员进行合同协商。确定现在要开始合同协商吗？",
            "是", "否");

    private static ActiveDialogSnapshot EnglishConfirmDialog() =>
        Dialog("Enter Contract Negotiations?",
            "You are about to enter contract negotiations without having spoken to the player's agent. Do you want to proceed to contract negotiations?",
            "Yes", "No");

    [Fact]
    public void IsStartContractNegotiationConfirmDialog_ChineseDialog_ReturnsTrue()
    {
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(ChineseConfirmDialog()));
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("开始合同协商？", "任意正文"));
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(null, "你即将在未和球员经纪人沟通的情况下开始与球员进行合同协商。"));
    }

    [Fact]
    public void IsStartContractNegotiationConfirmDialog_EnglishDialog_ReturnsTrue()
    {
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(EnglishConfirmDialog()));
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("Start Contract Negotiations", string.Empty));
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(null, "Confirm1749837424"));
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("Dialog", "You are about to proceed to contract negotiations."));
    }

    [Fact]
    public void IsStartContractNegotiationConfirmDialog_IsCaseInsensitive()
    {
        Assert.True(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(
            "ENTER CONTRACT NEGOTIATIONS?", "WITHOUT HAVING SPOKEN TO THE AGENT"));
    }

    [Fact]
    public void IsStartContractNegotiationConfirmDialog_UnrelatedDialogs_ReturnFalse()
    {
        Assert.False(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog((ActiveDialogSnapshot?)null));
        Assert.False(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog((string?)null, (string?)null));
        Assert.False(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("确认转会", "你确定要接受这份转会报价吗？"));
        Assert.False(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("有受伤的球员", "球员受伤了，需要换人。"));
        Assert.False(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("确认战术调整", "在这个进球后照常进行战术变化"));
        Assert.False(ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog("球员拒绝", "The player has rejected your contract offer."));
    }

    [Fact]
    public void FormatDialogBlockedNote_OpenDialog_ReturnsActionableGuidance()
    {
        var note = ContractNegotiationDialogRules.FormatDialogBlockedNote(ChineseConfirmDialog());

        Assert.NotNull(note);
        Assert.Contains("开始合同协商？", note);
        Assert.Contains("buttons: 是, 否", note);
        Assert.Contains("respond_dialog", note);
    }

    [Fact]
    public void FormatDialogBlockedNote_NoButtons_OmitsButtonList()
    {
        var note = ContractNegotiationDialogRules.FormatDialogBlockedNote(Dialog("开始合同协商？", "正文"));

        Assert.NotNull(note);
        Assert.DoesNotContain("buttons:", note);
        Assert.Contains("respond_dialog", note);
    }

    [Fact]
    public void FormatDialogBlockedNote_NoOpenDialog_ReturnsNull()
    {
        Assert.Null(ContractNegotiationDialogRules.FormatDialogBlockedNote(null));
        Assert.Null(ContractNegotiationDialogRules.FormatDialogBlockedNote(new ActiveDialogSnapshot { IsOpen = false, Title = "开始合同协商？" }));
    }

    [Fact]
    public void EvaluateStartRenewalOutcome_NegotiationActive_ReturnsApplied()
    {
        var (status, readback, message) = ContractNegotiationDialogRules.EvaluateStartRenewalOutcome(
            true, "Terms", null, false, null, "Suslov", "PersonOfferContract");

        Assert.Equal(VerificationStatus.Applied, status);
        Assert.Equal("Terms", readback);
        Assert.Contains("Suslov", message);
        Assert.Contains("get_contract_negotiation", message);
    }

    [Fact]
    public void EvaluateStartRenewalOutcome_ConversationActive_ReturnsApplied()
    {
        var (status, readback, message) = ContractNegotiationDialogRules.EvaluateStartRenewalOutcome(
            false, null, null, true, "ContractDiscussion", "Suslov", "PersonOfferContract");

        Assert.Equal(VerificationStatus.Applied, status);
        Assert.Equal("ContractDiscussion", readback);
        Assert.Contains("get_active_conversation", message);
    }

    [Fact]
    public void EvaluateStartRenewalOutcome_BlockingDialog_ReturnsPendingInGame()
    {
        var (status, readback, message) = ContractNegotiationDialogRules.EvaluateStartRenewalOutcome(
            false, null, ChineseConfirmDialog(), false, null, "Suslov", "PersonOfferContract");

        Assert.Equal(VerificationStatus.PendingInGame, status);
        Assert.Equal("开始合同协商？", readback);
        Assert.Contains("respond_dialog", message);
        Assert.Contains("buttons: 是, 否", message);
    }

    [Fact]
    public void EvaluateStartRenewalOutcome_NothingOpened_ReturnsUnverified()
    {
        var (status, readback, message) = ContractNegotiationDialogRules.EvaluateStartRenewalOutcome(
            false, null, null, false, null, "Suslov", "PersonOfferContract");

        Assert.Equal(VerificationStatus.Unverified, status);
        Assert.Equal("NoNegotiationPanel", readback);
        Assert.Contains("Suslov", message);
        Assert.Contains("get_contract_negotiation", message);
    }
}
