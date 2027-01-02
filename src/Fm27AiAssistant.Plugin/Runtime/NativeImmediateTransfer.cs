using SI.Bindable;
using SI.Core;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

// FM mounts this panel above the inbox without a DialogManager entry or a dialog-title.
// Only expose its own actions. Other dialogs and automatic confirmation helpers must not press them.
internal static class NativeImmediateTransfer
{
    private const string Request = "EventToPluginContext,EventFmxRequestImmediateTransfer,ClosePanelEventContext";

    // All calls run on FM's UI thread. Never expose native addresses to the client.
    private static IntPtr _anchor;
    private static string? _instance;

    internal static ActiveDialogSnapshot? Read(out SIButton? confirm, out SIButton? cancel)
    {
        confirm = cancel = null;
        SIButton? anchor = null;
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.name != "button-primary-label" || !NativeUiTableHelper.IsShown(element) ||
                element.TryCast<SIButton>() is not { } button || NativeGameFlow.DescribeButtonEvents(button) != Request)
                continue;
            if (anchor != null && anchor.Pointer != button.Pointer)
            {
                _instance = null;
                return ImmediateTransferRules.Create("", "", "", "", "");
            }
            anchor = button;
        }
        if (anchor == null)
        {
            _instance = null;
            return null;
        }
        if (_instance == null || _anchor != anchor.Pointer)
        {
            _anchor = anchor.Pointer;
            _instance = Guid.NewGuid().ToString("N");
        }

        var root = anchor.parent;
        for (var depth = 0; root?.parent != null && depth < 16; depth++, root = root.parent)
        {
            if (root.Q<VisualElement>("TextTitle") is not { } title || !NativeUiTableHelper.IsShown(title) ||
                root.Q<VisualElement>("TextDescription") is not { } description || !NativeUiTableHelper.IsShown(description))
                continue;

            var buttons = new List<SIButton>();
            NativeGameFlow.CollectButtonsUnder(root, b =>
            {
                if (NativeUiTableHelper.IsShown(b)) buttons.Add(b);
            });
            if (buttons.Count(b => b.name == "button-primary-label") != 1) break;
            var secondary = buttons.Where(b => b.name == "button-secondary-label").ToList();
            if (secondary.Count != 1 || NativeGameFlow.DescribeButtonEvents(secondary[0]) != "ClosePanelEventContext") break;
            if (secondary[0].enabledInHierarchy) cancel = secondary[0];
            var amounts = buttons.Where(b => b.Events is null or { Count: 0 })
                .Select(NativeGameFlow.ReadButtonText).Where(ConversationOptionRules.IsCashAmount).ToList();
            if (anchor.enabledInHierarchy && amounts.Count == 1) confirm = anchor;
            return ImmediateTransferRules.Create(NativeGameFlow.ReadButtonText(title),
                NativeGameFlow.ReadButtonText(description), amounts.Count == 1 ? amounts[0] : "",
                confirm is null ? "" : NativeGameFlow.ReadButtonText(confirm),
                cancel is null ? "" : NativeGameFlow.ReadButtonText(cancel)) with { ImmediateTransferInstance = _instance };
        }
        // A mounting or ambiguous panel still blocks Continue.
        return ImmediateTransferRules.Create("", "", "", "", "");
    }

    internal static bool Answer(string? key, string? title, string action, string? label)
    {
        var current = Read(out var confirm, out var cancel);
        if (current is null || !ImmediateTransferRules.CanAnswer(current, key, title, action, label)) return false;
        var button = current.PrimaryLabel == label ? confirm : cancel;
        if (button is null || !button.enabledInHierarchy || !NativeUiTableHelper.IsShown(button)) return false;
        // Never fall back to queueing the event a second time on an ambiguous native exception.
        button.SimulateButtonClick(true);
        return true;
    }
}
