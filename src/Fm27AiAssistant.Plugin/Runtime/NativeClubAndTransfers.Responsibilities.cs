using FM.GamePlugin;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using SI.Interop;
using Duty = Fm27AiAssistant.Core.Domain.StaffResponsibilityRules.Duty;
using DutyKey = Fm27AiAssistant.Core.Domain.StaffResponsibilityRules.Key;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeClubAndTransfers
{
    private sealed record DutyEditor(InteropReference Session, string SelectedTab, bool? CanRevert,
        List<Duty> Rows, Dictionary<DutyKey, (int TabIndex, InteropReference Target, string Category)> Targets);

    // A group, a tab and a duty all expose ResponsibilityName. Only rows in the
    // current editor's ResponsibilityList are individual assignable duties.
    private static DutyEditor? ReadDutyEditor()
    {
        const string root = "fm27ai.staff.duties";
        var bound = false;
        string Text(string path)
        {
            var value = BindingAccess.TryGetOrBindValue(path, ref bound);
            return value?.DataType?.Name == "TranslationID"
                ? BindingAccess.ReadTranslation(value.As<SI.Translation.TranslationID>()).Trim()
                : BindingAccess.FormatTypedValue(value).Trim();
        }
        bool? Flag(string path) => Text(path) switch
        {
            "1" => true, "0" => false,
            var text => bool.TryParse(text, out var value) ? value : null
        };
        static bool Bind(string path, TypedValue entry) => entry is { IsNull: false } &&
            (BindingAccess.TryGetValue(path)?.Pointer == entry.Pointer ||
             BindingAccess.TrySetNode(path, entry) && BindingAccess.TryGetValue(path)?.Pointer == entry.Pointer);

        TypedValue? session = null;
        var elements = NativeUiTableHelper.AllElements();
        // The confirmation control may only be displayed after the first edit.
        // Resolve its target even then, but only while this screen is active.
        var tabsShown = elements.Any(e => e.name == "StaffResponsibilitiesRadioGroup" &&
            e.TryCast<SIRadioGroup>() is not null && NativeUiTableHelper.IsShown(e));
        foreach (var e in elements)
        {
            if (!tabsShown && (e.TryCast<SIButton>() is null || !NativeUiTableHelper.IsShown(e))) continue;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
            {
                if (GameActionExecutor.ReadEventContextId(ctx) != nameof(InteropEventIDs.EventFmxResponsibilitySettingsChangeConfirm) ||
                    !string.Equals(NativeUiTableHelper.ReadEventPageGuid(ctx), ResponsibilitiesPageGuid,
                        StringComparison.OrdinalIgnoreCase)) continue;
                var target = NativeUiTableHelper.ReadEventTargetHandlerValue(ctx);
                if (target is null || session is not null && session.Get()?.Pointer != target.Get()?.Pointer) return null;
                session = target;
            }
        }
        if (session?.Get()?.TryCast<InteropReference>() is not { } editor || !Bind(root, session)) return null;

        var tabs = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(root + ".ResponsibilityTabList", ref bound));
        if (tabs is not { Count: > 0 and <= 32 }) return null;
        var result = new DutyEditor(editor, Text(root + ".SelectedResponsibilityTab.ResponsibilityTabID"),
            Flag(root + ".CanRevert"), new(), new());
        for (var t = 0; t < tabs.Count; t++)
        {
            var tab = $"{root}.tabs.{t}";
            if (!Bind(tab, tabs[t])) return null;
            var area = Text(tab + ".ResponsibilityName");
            var tabId = Text(tab + ".ResponsibilityTabID");
            var groups = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(tab + ".ResponsibilityGroupList", ref bound));
            if (tabId.Length == 0 || groups is null || groups.Count > 128) return null;
            for (var g = 0; g < groups.Count; g++)
            {
                var group = $"{tab}.groups.{g}";
                if (!Bind(group, groups[g])) return null;
                var groupId = Text(group + ".ResponsibilityGroupID");
                var team = Text(group + ".ResponsibilityGroupTeamType");
                var category = $"{area} / {Text(group + ".ResponsibilityName")}";
                var rows = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(group + ".ResponsibilityList", ref bound));
                if (groupId.Length == 0 || team.Length == 0 || rows is null || rows.Count > 256) return null;
                for (var i = 0; i < rows.Count; i++)
                {
                    var path = $"{group}.duties.{i}";
                    if (!Bind(path, rows[i]) || rows[i].Get()?.TryCast<InteropReference>() is not { } reference) return null;
                    var id = new DutyKey(tabId, groupId, team, Text(path + ".ResponsibilityName"));
                    if (id.Duty.Length == 0 || Flag(path + ".IsUserInControl") is not { } human ||
                        !result.Targets.TryAdd(id, (t, reference, category))) return null;
                    result.Rows.Add(new Duty(id, human, Text(path + ".StaffMemberInCharge.Name"),
                        Flag(path + ".CanHumanTakeControl") is true, Flag(path + ".CanHumanChange") is true));
                }
            }
        }
        return result.Rows.Count == 0 ? null : result;
    }

    public static StaffResponsibilitiesSnapshot ReadStaffResponsibilitiesOnMainThread()
    {
        DutyEditor? editor;
        try { editor = ReadDutyEditor(); }
        catch (Exception ex)
        {
            return new StaffResponsibilitiesSnapshot { Note = "Could not inspect the responsibilities editor. " + ex.Message };
        }
        return new StaffResponsibilitiesSnapshot
        {
            IsPageOpen = editor is not null,
            Duties = editor?.Rows.Select(d => new StaffResponsibilityEntry
            {
                Duty = d.Id.Duty, Category = editor.Targets[d.Id].Category, IsDelegated = !d.Human,
                AssignedTo = d.Human ? "Human" : d.Holder
            }).ToList() ?? new(),
            NavigationHint = editor is null ? "Open responsibilities and wait for complete individual duty bindings." : null,
            Note = editor?.CanRevert switch
            {
                true => "Unconfirmed responsibility edits. Do not overwrite them.",
                false => "Use the unique full duty name. assignee supports human or delegate.",
                _ => "The editor or its pending state could not be verified. Do not infer who holds a duty."
            }
        };
    }

    private static bool SelectDutyTab(int index)
    {
        var radios = NativeUiTableHelper.AllElements()
            .Where(e => e.name == "StaffResponsibilitiesRadioGroup" && NativeUiTableHelper.IsShown(e))
            .Select(e => e.TryCast<SIRadioGroup>()).Where(e => e is not null).ToList();
        if (radios.Count != 1 || radios[0]?.m_radioButtons is not { } buttons || index >= buttons.Count ||
            buttons[index]?.TryCast<SIRadioButton>() is not { enabledInHierarchy: true } radio) return false;
        radio.OnClickedOrSubmitted();
        return true;
    }

    private static bool DutyScreenSafe()
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        return header.CanApplyWrites && !header.Match.IsDuringMatch &&
               NativeGameFlow.ReadActiveDialogOnMainThread() is not { IsOpen: true };
    }

    public static async Task<GameActionApplyResult> ExecuteManageStaffResponsibilityAsync(ActionStep step, CancellationToken ct)
    {
        static GameActionApplyResult Reject(string reason) => new()
        {
            ObservedStatus = VerificationStatus.Rejected, Submitted = false, Message = reason
        };

        var duty = step.Parameters.GetValueOrDefault("duty");
        if (string.IsNullOrWhiteSpace(duty) ||
            StaffResponsibilityRules.RequestedControl(step.Parameters.GetValueOrDefault("assignee")) is not { } take)
            return Reject("Provide the complete duty and assignee=human or delegate. No named staff assignment was made.");

        var sent = false;
        string? before = null;
        GameActionApplyResult Unknown(string reason) => new()
        {
            ObservedStatus = VerificationStatus.Unverified, Submitted = true, Message = reason, ReadbackBefore = before
        };
        try
        {
            if (!await MainThreadDispatcher.RunAsync(DutyScreenSafe, ct))
                return Reject("Resolve the active dialog or match before changing a duty.");
            await QueryStaffResponsibilitiesAutoNavAsync(ct);
            var initial = await MainThreadDispatcher.RunAsync(ReadDutyEditor, ct);
            if (initial is null || initial.CanRevert is not false ||
                StaffResponsibilityRules.UniqueDuty(initial.Rows, duty) is not { } target)
                return Reject("A clean editor and a single, exact duty match are required. No changes sent.");
            before = $"{target.Id.Duty}: {(target.Human ? "human" : "delegate " + target.Holder)}";
            if (target.Human == take)
                return new GameActionApplyResult
                {
                    ObservedStatus = VerificationStatus.Applied, ReadbackBefore = before, ReadbackAfter = before,
                    Message = "The requested control state already holds. No changes sent."
                };
            if (!StaffResponsibilityRules.CanToggle(target, take, initial.CanRevert))
                return Reject("FM27 does not permit this duty change.");
            if (initial.SelectedTab != target.Id.Tab)
            {
                if (!await MainThreadDispatcher.RunAsync(() => DutyScreenSafe() && SelectDutyTab(initial.Targets[target.Id].TabIndex), ct))
                    return Reject("The matching responsibilities tab could not be selected.");
                await Task.Delay(450, ct);
            }

            // Re-bind after navigation. Do not toggle a group, a hidden tab or another row.
            var toggled = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!DutyScreenSafe() || ReadDutyEditor() is not { } fresh ||
                    fresh.Session.Pointer != initial.Session.Pointer || fresh.SelectedTab != target.Id.Tab ||
                    StaffResponsibilityRules.UniqueDuty(fresh.Rows, duty) != target ||
                    !StaffResponsibilityRules.CanToggle(target, take, fresh.CanRevert) ||
                    BindingAccess.Interop is not { } interop) return false;
                sent = true;
                interop.SendEvent((uint)InteropEventIDs.EventFmxResponsibilityTakeOrDelegateControl,
                    fresh.Targets[target.Id].Target, null!);
                return true;
            }, ct);
            if (!toggled) return Reject("The selected duty or edit session changed. No changes sent.");

            // A draft becoming visible is not proof of confirmation. Only confirm
            // after checking the entire editor for unrelated changes.
            foreach (var draft in new[] { true, false })
            {
                GameActionApplyResult? result = null;
                var verified = false;
                for (var i = 0; i < 12 && !verified; i++)
                {
                    await Task.Delay(300, ct);
                    verified = await MainThreadDispatcher.RunAsync(() =>
                    {
                        if (!DutyScreenSafe() || ReadDutyEditor() is not { } actual ||
                            actual.Session.Pointer != initial.Session.Pointer || actual.SelectedTab != target.Id.Tab ||
                            !StaffResponsibilityRules.OnlyRequestedChange(initial.Rows, actual.Rows, target.Id, take, actual.CanRevert, draft))
                            return false;
                        if (draft)
                        {
                            if (BindingAccess.Interop is not { } interop) return false;
                            interop.SendEvent((uint)InteropEventIDs.EventFmxResponsibilitySettingsChangeConfirm, actual.Session, null!);
                        }
                        else
                        {
                            var holder = actual.Rows.Single(r => r.Id == target.Id).Holder;
                            result = new GameActionApplyResult
                            {
                                Submitted = true, ObservedStatus = VerificationStatus.Applied, ReadbackBefore = before,
                                ReadbackAfter = $"{target.Id.Duty}: {(take ? "human" : "delegate " + holder)}",
                                Message = "The individual duty was confirmed and read back. Other assignments are unchanged."
                            };
                        }
                        return true;
                    }, ct);
                }
                if (!verified) return Unknown(draft
                    ? "Duty change sent. Draft or other assignments not verified. No confirmation sent. Inspect responsibilities."
                    : "Confirmation sent. Final duty or editor not verified. Inspect responsibilities and dialogs.");
                if (result is not null) return result;
            }
            return Unknown("Verify the current duty in FM27.");
        }
        catch (Exception ex) when (sent || ex is not OperationCanceledException)
        {
            return sent ? Unknown("Duty change attempted. Verify before proceeding. " + ex.Message)
                        : Reject("Could not bind the current duty. " + ex.Message);
        }
    }
}
