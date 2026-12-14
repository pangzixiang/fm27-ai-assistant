using FM.UI;
using FM.UI.Widgets;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeClubAndTransfers
{
    // Keep the ID resolved for a name-only approach. A later proposal cannot verify the earlier attempt.
    private sealed record StaffApproach(string StepId, int Id, string Name, string Branch, string Day, int Generation);
    private static StaffApproach? _staffApproach;

    // The visible speaker's Job is their previous occupation. Only negotiation.primaryjob
    // is the role on the draft. Never inherit the last player offer or its submitted flag.
    private static ContractNegotiationSnapshot? ReadStaffPanel(List<VisualElement> elements, string? playerQuery)
    {
        var roots = elements.Where(e => e.name == "ContractNegotiationTool" && NativeUiTableHelper.IsShown(e)).ToList();
        if (roots.Count == 0) return null;
        var speakers = new List<string>();
        var reports = new List<string>();
        string? role = null, length = null, wage = null;
        var comments = new List<string>();
        var actions = new List<string>();
        var staffForm = false;
        var currentOffer = true;
        foreach (var el in StaffPanelElements(roots[0]))
        {
            if (el.name == "StandardButton" && el.enabledInHierarchy && el.TryCast<SIButton>() is { } button &&
                NativeGameFlow.DescribeButtonEvents(button).Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
            {
                var label = NativeGameFlow.ReadButtonText(button).Trim();
                if (label.Length > 0) actions.Add(label);
            }
            if (el.TryCast<SIDropdown>() is { } dropdown)
            {
                switch (dropdown.SelectionValueBinding?.Path?.ToLowerInvariant())
                {
                    case "negotiation.negotiationdisplaymode": currentOffer = dropdown.SelectedIndex == 0; break;
                    case "negotiation.primaryjob": role = NativeUiTableHelper.ReadLabel(el); staffForm = true; break;
                    case "negotiation.enddate": length = NativeUiTableHelper.ReadLabel(el); break;
                }
            }
            if (el.TryCast<TextElement>() is not { } text) continue;
            var path = NativeUiTableHelper.TextBindingPath(text);
            var value = NativeUiTableHelper.ReadPlainText(text).Trim();
            if (value.Length == 0) continue;
            if (path == "Person.Name" && NativeUiTableHelper.HasAncestorNamed(el, "PrimarySender")) speakers.Add(value);
            if (path == "Person.Name" && NativeUiTableHelper.HasAncestorNamed(el, "nonplayer-visible")) reports.Add(value);
            if (path == "bubble.DisplayString" && NativeUiTableHelper.HasAncestorNamed(el, "NPCBubbleFrame")) comments.Add(value);
            if (path == "cashselection.foreignvalue.displayvalue" && NativeUiTableHelper.HasAncestorNamed(el, "wage-term")) wage = value;
        }
        if (!staffForm && reports.Count == 0) return null;
        var name = StaffNegotiationRules.ReportedSpeaker(speakers, reports);
        var verified = roots.Count == 1 && currentOffer && name != null &&
            _staffApproach is { } target && string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase) &&
            IsCurrentStaffTarget(target);
        var feedback = string.Join(" ", comments);
        var stage = StaffNegotiationRules.Stage(actions, feedback);
        var dialogNote = ContractNegotiationDialogRules.FormatDialogBlockedNote(NativeGameFlow.ReadActiveDialogOnMainThread());
        return new ContractNegotiationSnapshot
        {
            IsActive = true, StaffId = verified ? _staffApproach!.Id : null, StaffName = name, StaffRole = role,
            PlayerMismatch = !string.IsNullOrWhiteSpace(playerQuery),
            Stage = stage.ToString(), WageText = wage, ContractLength = length, AgentComment = feedback,
            AvailableActions = actions, SubmittedToGame = stage == ContractNegotiationStage.Submitted,
            Note = dialogNote ?? (verified ? null : "Check the active staff member and current offer. Staff actions are blocked until verified."),
            NextAction = dialogNote ?? (verified ? StaffNegotiationRules.NextAction(stage) : "Check the staff negotiation before proceeding.")
        };
    }

    private static IEnumerable<VisualElement> StaffPanelElements(VisualElement root)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (element.resolvedStyle.display == DisplayStyle.None) continue;
            if ((element.name == "StandardButton" || element.TryCast<SIDropdown>() != null ||
                 element.TryCast<TextElement>() != null) && NativeUiTableHelper.IsShown(element)) yield return element;
            var children = element.hierarchy;
            for (var i = children.childCount - 1; i >= 0; i--) stack.Push(children.ElementAt(i));
        }
    }

    private static bool IsCurrentStaffTarget(StaffApproach target)
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var path = GameStateReader.StaffSearchPath(target.Id);
        return target.Generation == GameStateReader.PullGen && header.Save.SaveBranchKey == target.Branch && header.CurrentDate == target.Day &&
            BindingAccess.TryReadString($"{path}.UniqueId") == target.Id.ToString() &&
            string.Equals(BindingAccess.TryReadString($"{path}.Name"), target.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<GameActionApplyResult> WaitForStaffApproachAsync(ActionStep step, int id, CancellationToken ct)
    {
        await MainThreadDispatcher.RunAsync(() =>
        {
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            _staffApproach = new(step.StepId, id, step.Parameters["staffName"], header.Save.SaveBranchKey, header.CurrentDate, GameStateReader.PullGen);
            return true;
        }, ct);
        return await PollStaffContractAsync(step, ct);
    }

    private static async Task<GameActionApplyResult> PollStaffContractAsync(ActionStep step, CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + 8_000;
        GameActionApplyResult result;
        do
        {
            await Task.Delay(250, ct);
            result = await MainThreadDispatcher.RunAsync(() => ReadbackStaffContract(step), ct);
            if (result.ObservedStatus != VerificationStatus.Unverified) break;
        } while (Environment.TickCount64 < deadline);
        return result with { Submitted = true };
    }

    private static FMCombobox? StaffWageControl()
    {
        var controls = NativeUiTableHelper.AllElements().Select(e => e.TryCast<FMCombobox>()).Where(box =>
            box?.m_numericInput != null && box.enabledInHierarchy && NativeUiTableHelper.IsShown(box) &&
            NativeUiTableHelper.HasAncestorNamed(box, "wage-term") &&
            NativeUiTableHelper.HasAncestorNamed(box, "ContractNegotiationTool", 60)).Take(2).ToList();
        return controls.Count == 1 ? controls[0] : null;
    }

    private static bool StaffLength(int years, bool edit)
    {
        var controls = NativeUiTableHelper.AllElements().Select(e => e.TryCast<SIDropdown>()).Where(d =>
            d?.SelectionValueBinding?.Path == "negotiation.enddate" && d.enabledInHierarchy &&
            NativeUiTableHelper.IsShown(d) && NativeUiTableHelper.HasAncestorNamed(d, "ContractNegotiationTool", 60)).Take(2).ToList();
        if (controls.Count != 1 || controls[0] is not { } dd || dd.m_choices is not { Count: > 0 } choices) return false;
        var labels = Enumerable.Range(0, choices.Count).Select(i => GameActionExecutor.ExtractChoiceText(choices[i]).Trim()).ToList();
        var index = StaffNegotiationRules.LengthIndex(labels, years);
        if (index < 0) return false;
        if (!edit || dd.SelectedIndex == index) return dd.SelectedIndex == index;
        dd.OnSelectionChangedInternal(index);
        if (dd.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
        return true;
    }

    private static async Task<GameActionApplyResult> ExecuteStaffContractAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters["operation"];
        var name = step.Parameters["staffName"];
        var id = int.Parse(step.Parameters["staffId"]);
        var role = step.Parameters.GetValueOrDefault("role");
        var wage = long.TryParse(step.Parameters.GetValueOrDefault("wage"), out var pay) ? pay : (long?)null;
        var length = int.TryParse(step.Parameters.GetValueOrDefault("lengthYears"), out var years) ? years : (int?)null;
        bool MayAct(bool editing = false)
        {
            if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }) return false;
            var panel = ReadContractNegotiationOnMainThread(null);
            return StaffNegotiationRules.CanAct(panel, op, id, name, role) ||
                editing && StaffNegotiationRules.CanAct(panel, "finalize", id, name, role);
        }

        if (op == "submit_offer" && (wage.HasValue || length.HasValue))
        {
            var edited = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!MayAct(editing: true)) return false;
                if (wage.HasValue && (StaffWageControl() is not { } box ||
                    !NativeFormAndPersonHelper.SetComboboxLongOnMainThread(box, wage.Value))) return false;
                return !length.HasValue || StaffLength(length.Value, edit: true);
            }, ct);
            if (!edited) return RejectRecruitment("Could not set staff terms. Inspect the draft. No offer sent.");
            await Task.Delay(300, ct);
        }

        var clicked = await MainThreadDispatcher.RunAsync(() =>
        {
            if (!MayAct() ||
                wage.HasValue && StaffWageControl()?.m_numericInput?.value != wage.Value ||
                length.HasValue && !StaffLength(length.Value, edit: false)) return false;
            var buttons = NativeUiTableHelper.AllElements().Where(e => e.name == "StandardButton" &&
                e.enabledInHierarchy && NativeUiTableHelper.HasAncestorNamed(e, "ContractNegotiationTool", 60) &&
                NativeUiTableHelper.IsShown(e)).Select(e => e.TryCast<SIButton>()).Where(b => b != null &&
                    NativeGameFlow.DescribeButtonEvents(b).Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) &&
                    ContractNegotiationRules.IsTargetButtonForOperation(op, NativeGameFlow.ReadButtonText(b))).ToList();
            if (buttons.Count != 1 || _staffApproach is not { } target || !PressButton(buttons[0]!)) return false;
            _staffApproach = target with { StepId = step.StepId };
            return true;
        }, ct);
        if (!clicked) return RejectRecruitment($"Staff '{op}' not submitted. Check contract_negotiation for the exact staff ID, name, role, terms, stage and enabled action.");
        return await PollStaffContractAsync(step, ct);
    }

    internal static GameActionApplyResult ReadbackStaffContract(ActionStep step)
    {
        var name = step.Parameters["staffName"];
        var op = step.Parameters["operation"];
        var approach = _staffApproach;
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        if (approach == null || approach.Branch != header.Save.SaveBranchKey || approach.Day != header.CurrentDate ||
            approach.Generation != GameStateReader.PullGen || approach.StepId != step.StepId ||
            !string.Equals(approach.Name, name, StringComparison.OrdinalIgnoreCase) ||
            step.Parameters.TryGetValue("staffId", out var expected) && expected != approach.Id.ToString())
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified,
                Message = $"No matching staff approach for {name} in this save on this day. Do not repeat the action." };

        var who = $"{name} (#{approach.Id})";
        if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true } dialog)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.PendingInGame,
                ReadbackAfter = $"dialogKey={dialog.DialogKey} {dialog.Title} {dialog.Body} [{string.Join(", ", dialog.Buttons)}]",
                Message = $"Staff action '{op}' for {who} is blocked by '{dialog.Title}'. Check get_game_flow_state and respond_dialog with expected_dialog_key, then check_proposal." };

        var panel = ReadContractNegotiationOnMainThread(null);
        if (op == "walk_away" && !IsNegotiationPanelOpen(panel))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied,
                ReadbackAfter = "Panel closed", Message = $"Closed the staff negotiation with {who}." };
        if (!StaffNegotiationRules.Matches(panel, approach.Id, name))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified,
                ReadbackAfter = $"staffId={approach.Id}, visible={panel.StaffName ?? panel.PlayerName}, stage={panel.Stage}",
                Message = $"Cannot confirm {who} in the active staff negotiation. Check contract_negotiation and the inbox before retrying." };

        var detail = $"staffId={approach.Id}, name={name}, role={panel.StaffRole}, stage={panel.Stage}, wage={panel.WageText}, length={panel.ContractLength}, actions=[{string.Join(", ", panel.AvailableActions)}], feedback={panel.AgentComment}";
        var role = step.Parameters.GetValueOrDefault("role");
        var result = op == "walk_away" ? VerificationStatus.Unverified : StaffNegotiationRules.Outcome(op, panel, role);
        var message = (op, result) switch
        {
            (_, VerificationStatus.Rejected) => $"Staff member {who} declined. {panel.AgentComment}",
            ("hire" or "renew", VerificationStatus.Applied) => $"Opened staff talks with {who} ({panel.Stage}). No offer sent or appointment confirmed.",
            ("submit_offer", VerificationStatus.Applied) => $"FM27 acknowledged terms for {who}. Stage: {panel.Stage}.",
            ("finalize", VerificationStatus.Applied) => $"FM27 confirmed the offer to {who}. Appointment is still pending.",
            _ => $"No verified outcome for '{op}' with {who} ({panel.Stage}). Do not repeat the action."
        };
        if (result != VerificationStatus.Rejected && role != null && !StaffNegotiationRules.RoleMatches(panel, role))
            message += $" Requested role '{role}', current role '{panel.StaffRole}'. Stop and check the role before offering terms.";
        else if (result != VerificationStatus.Unverified)
            message += $" {panel.NextAction}";
        return new GameActionApplyResult { ObservedStatus = result, ReadbackAfter = detail, Message = message };
    }
}
