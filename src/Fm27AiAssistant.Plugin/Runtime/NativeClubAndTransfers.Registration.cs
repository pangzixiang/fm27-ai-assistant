using FM.UI;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using Editor = Fm27AiAssistant.Core.Domain.RegistrationDraftRules.Editor;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeClubAndTransfers
{
    // Human.Team.NextSquadRegistration may refer to another competition. Only use
    // the current registration page's event targets or its own mounted editor.
    private static Editor? ReadRegistrationEditorOnMainThread(string competition)
    {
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
                if (value is { IsNull: false } && value.Get()?.TryCast<SquadRegistrationEditSession>() is { } editor)
                    targets.TryAdd(editor.Pointer, value);
            }
            foreach (var e in elements)
            {
                if (e.TryCast<SIButton>() is null || !NativeUiTableHelper.IsShown(e)) continue;
                foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
                    if (string.Equals(NativeUiTableHelper.ReadEventPageGuid(ctx), RegistrationPageGuid, StringComparison.OrdinalIgnoreCase))
                        Add(NativeUiTableHelper.ReadEventTargetHandlerValue(ctx));
            }
            if (targets.Count == 0)
            {
                foreach (var (path, node) in BindingAccess.WalkTree())
                {
                    if (!path.Contains(RegistrationPageGuid, StringComparison.OrdinalIgnoreCase) ||
                        node.Value?.DataType?.Name != nameof(SquadRegistrationEditSession)) continue;
                    Add(node.Value);
                }
            }
            if (targets.Count != 1) return null;

            const string root = "fm27ai.registration.editor";
            var bound = false;
            static bool Bind(string path, TypedValue value) =>
                BindingAccess.TryGetValue(path)?.Pointer == value.Pointer ||
                BindingAccess.TrySetNode(path, value) && BindingAccess.TryGetValue(path)?.Pointer == value.Pointer;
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
            var changed = Flag("HasMadeChanges");
            var undo = Flag("CanUndoChanges");
            int? count = int.TryParse(Text("RegisteredPlayersCount"), out var total) ? total : null;
            var list = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(root + ".RegisteredPlayers", ref bound));
            List<int>? ids = null;
            if (list is { Count: <= 512 } && list.Count == count)
            {
                ids = new();
                for (var i = 0; i < list.Count; i++)
                {
                    var row = list[i];
                    var slot = $"registered.{i}";
                    if (row is null || row.IsNull || !Bind($"{root}.{slot}", row)) break;
                    var person = row.Get()?.TryCast<PersonReference>() is not null ? slot : slot + ".Player";
                    if (int.TryParse(Text(person + ".UniqueId"), out var id)) ids.Add(id);
                }
            }
            return new Editor(name, shortName, changed, undo, count, ids);
        }
        catch { return null; }
    }

    private static async Task<SquadRegistrationSnapshot> ReconcileRegistrationAsync(
        SquadRegistrationSnapshot page, CancellationToken ct)
    {
        if (!page.IsPageOpen) return page;
        SquadRegistrationSnapshot result;
        for (var attempt = 0; ; attempt++)
        {
            if (attempt > 0) await Task.Delay(150, ct);
            var editor = await MainThreadDispatcher.RunAsync(() => ReadRegistrationEditorOnMainThread(page.CompetitionName), ct);
            result = RegistrationDraftRules.Reconcile(page, editor);
            if (result.HasMadeChanges.HasValue || attempt == 2) return result;
        }
    }
}
