using FM.UI;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using Editor = Fm27AiAssistant.Core.Domain.RegistrationDraftRules.Editor;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeClubAndTransfers
{
    private static IntPtr _lastRegistrationEditor;
    private static string _registrationRoot = string.Empty;

    // Human.Team.NextSquadRegistration may refer to another competition. Only use
    // the current registration page's event targets or its own mounted editor.
    private static Editor? ReadRegistrationEditorOnMainThread(string competition) =>
        ReadRegistrationEditorOnMainThread(competition, out _);

    private static Editor? ReadRegistrationEditorOnMainThread(string competition, out string diagnostic)
    {
        diagnostic = "competition selector";
        try
        {
            var elements = NativeUiTableHelper.AllElements();
            var selectors = elements.Where(IsRegistrationCompetitionSelector).Take(2).ToArray();
            if (selectors.Length != 1 || string.IsNullOrWhiteSpace(competition) ||
                !NativeGameFlow.ReadButtonText(selectors[0]).Trim().Equals(competition, StringComparison.OrdinalIgnoreCase))
                return null;

            var targets = new Dictionary<IntPtr, TypedValue>();
            void Add(TypedValue? value)
            {
                if (value is not { IsNull: false }) return;
                try
                {
                    if (value.Get()?.TryCast<SquadRegistrationEditSession>() is { } editor)
                        targets.TryAdd(editor.Pointer, value);
                }
                catch { /* Not a registration reference. */ }
            }
            // A checkbox can be bound to a nested list item. Follow that actual
            // control up to the edit session, independently of the navigation route.
            diagnostic = "registration row bindings";
            var linked = false;
            var visibleRows = new HashSet<IntPtr>();
            var bindings = BindingAccess.Bindings;
            if (bindings is not null)
            {
                foreach (var (_, box) in FindRegistrationSwitchesOnMainThread().Take(3))
                {
                    var key = box.m_valueKey;
                    for (var node = bindings.GetNode(ref key); node is not null; node = node.Parent)
                    {
                        if (node.Value?.Get()?.TryCast<SquadRegistrationPlayersReference>() is { } row)
                            visibleRows.Add(row.Pointer);
                        if (node.Value?.Get()?.TryCast<SquadRegistrationEditSession>() is { } owner)
                        {
                            targets.TryAdd(owner.Pointer, node.Value);
                            linked = true;
                            break;
                        }
                        if (node.Name?.StartsWith(RegistrationPageGuid, StringComparison.OrdinalIgnoreCase) == true)
                        {
                            for (var child = node.FirstChild; child is not null; child = child.NextSibling)
                                Add(child.Value);
                            linked = targets.Count > 0;
                            break;
                        }
                    }
                }
            }
            if (targets.Count == 0)
            {
                foreach (var e in elements)
                {
                    if (e.TryCast<SIButton>() is null || !NativeUiTableHelper.IsShown(e)) continue;
                    foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
                    {
                        if (!string.Equals(NativeUiTableHelper.ReadEventPageGuid(ctx), RegistrationPageGuid,
                                StringComparison.OrdinalIgnoreCase)) continue;
                        Add(NativeUiTableHelper.ReadEventTargetHandlerValue(ctx));
                        Add(NativeUiTableHelper.NearestNodeValue(ctx, "SquadRegistration"));
                        linked = targets.Count > 0;
                    }
                }
            }
            if (targets.Count == 0)
            {
                // Reference type names and the FM.UI class differ in casing.
                // Multiple aliases of a single editor count once. Never create
                // a fresh editor or open a different competition for verification.
                diagnostic = "mounted sessions";
                var mounted = new Dictionary<IntPtr, TypedValue>();
                foreach (var (path, node) in BindingAccess.WalkTree())
                {
                    if (path.StartsWith("fm27ai.", StringComparison.Ordinal)) continue;
                    if (!path.EndsWith("SquadRegistration", StringComparison.OrdinalIgnoreCase) &&
                        !path.EndsWith("SquadRegistrationComps", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(node.Value?.DataType?.Name, nameof(SquadRegistrationEditSession),
                            StringComparison.OrdinalIgnoreCase)) continue;
                    if (node.Value is not { IsNull: false } value ||
                        value.Get()?.TryCast<SquadRegistrationEditSession>() is not { } editor) continue;
                    mounted.TryAdd(editor.Pointer, value);
                    if (path.Contains(RegistrationPageGuid, StringComparison.OrdinalIgnoreCase))
                        targets.TryAdd(editor.Pointer, value);
                }
                linked = targets.Count == 1;
                if (targets.Count == 0 && mounted.Count == 1)
                    targets = mounted;
                diagnostic = $"mounted editors={mounted.Count}, page targets={targets.Count}";
            }
            if (targets.Count != 1) return null;
            diagnostic = "editor binding";
            // Reopening the same competition can allocate a new session. A
            // previously bound subtree can keep the first session alive.
            var pointer = targets.Keys.Single();
            if (_lastRegistrationEditor != pointer || _registrationRoot.Length == 0)
            {
                _lastRegistrationEditor = pointer;
                _registrationRoot = NativeUiTableHelper.NextTempRoot("registration");
            }
            var root = _registrationRoot;
            var bound = false;
            static bool Bind(string path, TypedValue value)
            {
                bool Matches() => BindingAccess.TryGetValue(path) is { } live &&
                    (live.Pointer == value.Pointer ||
                     live.Get() is { } reference && reference.Pointer == value.Get()?.Pointer);
                return Matches() || BindingAccess.TrySetNode(path, value) && Matches();
            }
            string Text(string key) => BindingAccess.CleanRichText(
                BindingAccess.TryReadOrBindString(root + "." + key, ref bound) ?? string.Empty).Trim();
            bool? Flag(string key) => Text(key) switch
            {
                "1" => true, "0" => false,
                var text => bool.TryParse(text, out var value) ? value : null
            };
            if (!Bind(root, targets.Values.Single())) return null;
            var name = Text("Competition.Name");
            var shortName = Text("Competition.ShortName");
            if (Text("SquadSelectionName").Equals(competition, StringComparison.OrdinalIgnoreCase))
                linked = true;
            var changed = Flag("HasMadeChanges");
            var undo = Flag("CanUndoChanges");
            int? count = int.TryParse(Text("RegisteredPlayersCount"), out var total) ? total : null;
            List<int>? ReadIds(string field)
            {
                var list = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(root + "." + field, ref bound));
                if (list is not { Count: <= 512 } || list.Count != count) return null;
                var ids = new List<int>();
                for (var i = 0; i < list.Count; i++)
                {
                    var row = list[i];
                    var slot = $"{root}.members.{field}.{i}";
                    if (row is null || row.IsNull || !Bind(slot, row)) return null;
                    var person = row.Get()?.TryCast<PersonReference>() is not null ? slot : slot + ".Player";
                    if (int.TryParse(BindingAccess.TryReadOrBindString(person + ".UniqueId", ref bound), out var id))
                        ids.Add(id);
                }
                return ids.Count == count ? ids : null;
            }
            var ids = ReadIds("RegisteredPlayers") ?? ReadIds("SelectedPlayers");
            // The dropdown uses the full competition title. Competition.Name
            // can be an abbreviated label. Only accept the visible title when
            // controls actually belong to this editor, never by a fuzzy match.
            if (!linked && visibleRows.Count >= 2)
            {
                foreach (var field in new[] { "Players", "PlayersToDisplay" })
                {
                    var rows = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(root + "." + field, ref bound));
                    if (rows is not { Count: > 0 and <= 512 }) continue;
                    var seen = new HashSet<IntPtr>();
                    for (var i = 0; i < rows.Count; i++)
                        if (rows[i]?.Get()?.TryCast<SquadRegistrationPlayersReference>() is { } row)
                            seen.Add(row.Pointer);
                    if (visibleRows.IsSubsetOf(seen)) { linked = true; break; }
                }
            }
            diagnostic = $"editor={name}/{shortName}, linked={linked}, visible rows={visibleRows.Count}, draft={changed}, count={count}, IDs={ids?.Count}";
            return new Editor(linked ? competition : name, shortName, changed, undo, count, ids);
        }
        catch (Exception ex) { diagnostic += " " + ex.GetType().Name; return null; }
    }

    private static async Task<SquadRegistrationSnapshot> ReconcileRegistrationAsync(
        SquadRegistrationSnapshot page, CancellationToken ct)
    {
        if (!page.IsPageOpen) return page;
        SquadRegistrationSnapshot result;
        for (var attempt = 0; ; attempt++)
        {
            if (attempt > 0) await Task.Delay(150, ct);
            var (editor, diagnostic) = await MainThreadDispatcher.RunAsync(() =>
            {
                var value = ReadRegistrationEditorOnMainThread(page.CompetitionName, out var reason);
                return (value, reason);
            }, ct);
            result = RegistrationDraftRules.Reconcile(page, editor);
            if (result.HasMadeChanges.HasValue) return result;
            if (attempt == 2) return result with { Note = result.Note + " Check: " + diagnostic };
        }
    }
}
