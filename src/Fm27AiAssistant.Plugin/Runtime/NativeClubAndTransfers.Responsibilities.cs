using FM.GamePlugin;
using FM.UI;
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

    // FM27 replaces the tab and group references after edits, even when
    // the outer session stays the same. Keep one root per editor generation.
    private static string _dutyRoot = "fm27ai.staff.duties";
    private static IntPtr _dutySession;
    private static void RefreshDutyBindings() => _dutyRoot = NativeUiTableHelper.NextTempRoot("duties");

    // Resolve a single editor from this page, never a global team-settings
    // object. A partial read can still report verified rows but cannot be edited.
    private static (DutyEditor? Editor, StaffResponsibilitiesSnapshot Snapshot, bool Bound) ScanDuties()
    {
        var root = _dutyRoot;
        var bound = false;
        var entries = new List<StaffResponsibilityEntry>();
        var elements = NativeUiTableHelper.AllElements();
        var page = elements.Any(e => e.name == "StaffResponsibilitiesRadioGroup" &&
            e.TryCast<SIRadioGroup>() is not null && NativeUiTableHelper.IsShown(e));
        var sessions = new Dictionary<IntPtr, TypedValue>();
        var visible = new Dictionary<IntPtr, TypedValue>();
        var canConfirm = false;
        var unresolvedConfirm = false;
        foreach (var e in elements)
        {
            if (e.TryCast<SIButton>() is null) continue;
            var shown = NativeUiTableHelper.IsShown(e);
            if (!page && !shown) continue;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
            {
                var ev = GameActionExecutor.ReadEventContextId(ctx);
                if (ev is not (nameof(InteropEventIDs.EventFmxResponsibilitySettingsChangeConfirm) or
                    nameof(InteropEventIDs.EventFmxConfirmTeamSettings) or
                    nameof(InteropEventIDs.EventFmxResponsibilityTakeOrDelegateControl)) ||
                    !string.Equals(NativeUiTableHelper.ReadEventPageGuid(ctx), ResponsibilitiesPageGuid,
                        StringComparison.OrdinalIgnoreCase)) continue;
                page = true;
                var target = NativeUiTableHelper.ReadEventTargetHandlerValue(ctx);
                if (ev == nameof(InteropEventIDs.EventFmxResponsibilityTakeOrDelegateControl))
                {
                    if (shown && target?.Get()?.TryCast<TeamSettingsEditSessionIndividualResponsibilityReference>() is { } row)
                        visible.TryAdd(row.Pointer, target);
                    continue;
                }
                // A general team-settings confirmation is evidence for reading
                // only. Do not send it in place of the individual duty workflow.
                var specific = ev == nameof(InteropEventIDs.EventFmxResponsibilitySettingsChangeConfirm);
                if (target?.Get()?.TryCast<TeamSettingsEditSessionReference>() is { } session)
                {
                    sessions.TryAdd(session.Pointer, target);
                    canConfirm |= specific;
                }
                else unresolvedConfirm |= specific;
            }
        }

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
        bool Bind(string path, TypedValue? value)
        {
            if (value is not { IsNull: false }) return false;
            // TypedValue can be a fresh wrapper. Only the very same non-null
            // interop object is an acceptable match across two wrappers.
            bool Matches(TypedValue? mounted) => mounted is { IsNull: false } &&
                (mounted.Pointer == value.Pointer ||
                 value.Get()?.TryCast<InteropReference>() is { } wanted && wanted.Pointer != IntPtr.Zero &&
                 mounted.Get()?.TryCast<InteropReference>()?.Pointer == wanted.Pointer);
            if (Matches(BindingAccess.TryGetValue(path))) return true;
            if (!BindingAccess.TrySetNode(path, value)) return false;
            bound = true;
            return Matches(BindingAccess.TryGetValue(path));
        }
        StaffResponsibilityEntry? Entry(string path, string category) =>
            StaffResponsibilityRules.ReadEntry(category, Text(path + ".ResponsibilityName"),
                Flag(path + ".IsUserInControl"), Text(path + ".StaffMemberInCharge.Name"));

        (DutyEditor?, StaffResponsibilitiesSnapshot, bool) Finish(string? issue, DutyEditor? editor = null)
        {
            if (page && entries.Count == 0 && visible.Count > 0 && visible.Count <= 256)
            {
                var i = 0;
                foreach (var value in visible.Values)
                {
                    var path = $"{root}.visible.{i++}";
                    if (Bind(path, value) && Entry(path, "") is { } entry) entries.Add(entry);
                }
                issue = "Visible individual duties only. " + issue;
            }
            return (issue is null ? editor : null, new StaffResponsibilitiesSnapshot
            {
                IsPageOpen = page,
                Duties = entries,
                NavigationHint = page ? null : "Open Club > Responsibilities.",
                Note = issue is not null ? "Read only. " + issue :
                    editor?.CanRevert is true ? "Unconfirmed responsibility edits. Do not overwrite them." :
                    "Use the unique full duty name. assignee supports human or delegate."
            }, bound);
        }

        if (!page) return Finish("The Club responsibilities tab is not visible.");
        if (sessions.Count == 0)
        {
            foreach (var (path, node) in BindingAccess.WalkTree())
                if (path.Contains(ResponsibilitiesPageGuid, StringComparison.OrdinalIgnoreCase) &&
                    node.Value is { IsNull: false } value &&
                    value.Get()?.TryCast<TeamSettingsEditSessionReference>() is { } session)
                    sessions.TryAdd(session.Pointer, value);
        }
        if (sessions.Count != 1) return Finish($"Expected one team-settings editor on this page, found {sessions.Count}.");
        var source = sessions.Values.Single();
        if (source.Get()?.TryCast<InteropReference>() is not { } editor)
            return Finish("Missing native team settings.");
        if (_dutySession != editor.Pointer)
        {
            _dutySession = editor.Pointer;
            RefreshDutyBindings();
            root = _dutyRoot;
        }
        if (!Bind(root, source))
            return Finish("Failed to bind the team-settings editor.");
        var tabs = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(root + ".ResponsibilityTabList", ref bound));
        if (tabs is not { Count: > 0 and <= 32 }) return Finish("ResponsibilityTabList is missing, empty or out of range.");
        var result = new DutyEditor(editor, Text(root + ".SelectedResponsibilityTab.ResponsibilityTabID"),
            Flag(root + ".CanRevert"), new(), new());
        string? incomplete = null;
        var unresolved = new Dictionary<string, int>();
        void RowIssue(string location, string reason)
        {
            incomplete ??= location;
            unresolved[reason] = unresolved.GetValueOrDefault(reason) + 1;
        }
        // Continue to bind siblings when the first group is cold. Child fields
        // appear on later Unity frames, so no one missing field should hide all rows.
        for (var t = 0; t < tabs.Count; t++)
        {
            var tab = $"{root}.tabs.{t}";
            if (!Bind(tab, tabs[t]))
            {
                tab = $"{root}.replacementTab{t}";
                if (!Bind(tab, tabs[t])) { incomplete ??= $"Tab {t} not bound."; continue; }
            }
            var area = Text(tab + ".ResponsibilityName");
            var tabId = Text(tab + ".ResponsibilityTabID");
            var groups = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(tab + ".ResponsibilityGroupList", ref bound));
            if (groups is null || groups.Count > 128) { incomplete ??= $"Tab {t} groups unavailable."; continue; }
            for (var g = 0; g < groups.Count; g++)
            {
                var group = $"{tab}.groups.{g}";
                if (!Bind(group, groups[g]))
                {
                    // Switching tabs may replace a group while its previous binding
                    // is still held. Resolve it independently, as for duty rows.
                    group = $"{root}.dutyGroups.t{t}g{g}";
                    if (!Bind(group, groups[g])) { incomplete ??= $"Group {t}/{g} not bound."; continue; }
                }
                var groupId = Text(group + ".ResponsibilityGroupID");
                var team = Text(group + ".ResponsibilityGroupTeamType");
                var category = $"{area} / {Text(group + ".ResponsibilityName")}";
                var rows = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(group + ".ResponsibilityList", ref bound));
                if (rows is null || rows.Count > 256) { incomplete ??= $"Group {t}/{g} duty list unavailable."; continue; }
                for (var i = 0; i < rows.Count; i++)
                {
                    var path = $"{group}.duties.{i}";
                    var value = rows[i];
                    string Location() => $"Duty {t}/{g}/{i} ({category}).";
                    if (value is null || value.IsNull)
                    { RowIssue(Location(), value is null ? "null slot" : "null TypedValue"); continue; }
                    var native = value.Get();
                    if (native?.TryCast<TeamSettingsEditSessionIndividualResponsibilityReference>() is not { } reference)
                    { RowIssue(Location(), "unexpected type " + (native?.GetIl2CppType()?.Name ?? value.DataType?.Name ?? "null")); continue; }
                    if (!Bind(path, value))
                    {
                        // An old nested path may still own another object. Use an
                        // independent slot and re-check its identity before reading.
                        path = $"{root}.dutyRows.t{t}g{g}i{i}";
                        if (!Bind(path, value)) { RowIssue(Location(), "unverified row binding"); continue; }
                    }
                    var title = Text(path + ".ResponsibilityName");
                    var human = Flag(path + ".IsUserInControl");
                    var holder = Text(path + ".StaffMemberInCharge.Name");
                    var take = Flag(path + ".CanHumanTakeControl");
                    var change = Flag(path + ".CanHumanChange");
                    var entry = StaffResponsibilityRules.ReadEntry(category, title, human, holder);
                    if (entry is null)
                    {
                        RowIssue(Location(), title.Length == 0 ? "missing ResponsibilityName" : "missing IsUserInControl");
                        continue;
                    }
                    entries.Add(entry);
                    var id = new DutyKey(tabId, groupId, team, entry.Duty);
                    if (tabId.Length == 0 || groupId.Length == 0 || team.Length == 0)
                    { RowIssue(Location(), "missing tab, group or team ID"); continue; }
                    if (!result.Targets.TryAdd(id, (t, reference, category)))
                    { RowIssue(Location(), "duplicate duty key"); continue; }
                    result.Rows.Add(new Duty(id, !entry.IsDelegated, entry.IsDelegated ? entry.AssignedTo : "",
                        take is true, change is true));
                }
            }
        }
        if (incomplete is not null)
        {
            var detail = string.Join(", ", unresolved.Take(6).Select(x => $"{x.Key} x{x.Value}"));
            return Finish($"Partial or unresolved duty list. {incomplete} {detail}".Trim());
        }
        if (result.Rows.Count == 0) return Finish("No individual duties were bound.");
        if (!canConfirm || unresolvedConfirm) return Finish("The dedicated duty confirmation target is missing or ambiguous.");
        if (result.SelectedTab.Length == 0) return Finish("SelectedResponsibilityTab is not bound.");
        if (result.CanRevert is null) return Finish("CanRevert is unknown. An unconfirmed draft may exist.");
        return Finish(null, result);
    }

    private static DutyEditor? ReadDutyEditor() => ScanDuties().Editor;

    public static StaffResponsibilitiesSnapshot ReadStaffResponsibilitiesOnMainThread() =>
        ReadDutySnapshot(out _);

    private static StaffResponsibilitiesSnapshot ReadDutySnapshot(out bool bound)
    {
        try
        {
            var scan = ScanDuties();
            bound = scan.Bound;
            return scan.Snapshot;
        }
        catch (Exception ex)
        {
            bound = false;
            return new StaffResponsibilitiesSnapshot { Note = "Could not inspect the responsibilities editor. " + ex.Message };
        }
    }

    private static bool SelectDutyTab(int index)
    {
        var radios = NativeUiTableHelper.AllElements()
            .Where(e => e.name == "StaffResponsibilitiesRadioGroup" && NativeUiTableHelper.IsShown(e))
            .Select(e => e.TryCast<SIRadioGroup>()).Where(e => e is not null).ToList();
        if (radios.Count != 1 || radios[0]?.m_radioButtons is not { } buttons || index >= buttons.Count ||
            buttons[index]?.TryCast<SIRadioButton>() is not { enabledInHierarchy: true } radio) return false;
        radio.OnClickedOrSubmitted();
        RefreshDutyBindings();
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
            var snapshot = await QueryStaffResponsibilitiesAutoNavAsync(ct);
            var initial = await MainThreadDispatcher.RunAsync(ReadDutyEditor, ct);
            if (initial is null) return Reject("No edit sent. " + snapshot.Note);
            if (initial.CanRevert is not false ||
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
                // Team settings repopulates the other tabs after changing selection.
                // Wait for a complete read, then repeat the guards at the point of use.
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    await Task.Delay(250, ct);
                    var editor = await MainThreadDispatcher.RunAsync(ReadDutyEditor, ct);
                    if (editor?.SelectedTab == target.Id.Tab) break;
                }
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
                RefreshDutyBindings();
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
                            RefreshDutyBindings();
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
