using BepInEx;
using FM.UI;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Collects
/// live Unity UI diagnostic probes for autonomous debugging and issue reporting.
/// </summary>
internal static class NativeScreenshotAndDiagnostics
{
    // Probe payload ceiling. Real totals and truncation flags are reported, so nothing is dropped silently.
    private const int MaxProbeButtons = 400;
    private const int MaxProbeDropdowns = 200;

    public static UiDiagnosticsProbeSnapshot ReadUiDiagnosticsProbeOnMainThread()
    {
        var flow = NativeGameFlow.ReadGameFlowStateOnMainThread();
        var buttons = new List<string>();
        var dropdowns = new List<string>();
        var buttonsTotal = 0;
        var dropdownsTotal = 0;
        var buttonsTruncated = false;
        var dropdownsTruncated = false;

        try
        {
            var seenBtn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenDd = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Always capture active modal dialog buttons first so they are never truncated by background screen buttons
            var dialogRoot = NativeGameFlow.FindActiveUiDialogRootOnMainThread();
            if (dialogRoot is not null)
            {
                NativeGameFlow.CollectButtonsUnder(dialogRoot, btn =>
                {
                    if (!NativeUiTableHelper.IsShown(btn) || !btn.enabledInHierarchy) return;
                    var text = NativeGameFlow.ReadButtonText(btn);
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    var entry = $"[DIALOG]{(string.IsNullOrWhiteSpace(btn.name) ? "SIButton" : btn.name)}[{text}]({ev})";
                    if (!seenBtn.Add(entry)) return;
                    if (buttons.Count < MaxProbeButtons) buttons.Add(entry);
                    else buttonsTruncated = true;
                });
            }

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.TryCast<SIButton>() is { } btn)
                {
                    var text = NativeGameFlow.ReadButtonText(btn);
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    var prefix = el.enabledInHierarchy ? string.Empty : "[DISABLED]";
                    var entry = $"{prefix}{(string.IsNullOrWhiteSpace(el.name) ? "SIButton" : el.name)}[{text}]({ev})";
                    if (!seenBtn.Add(entry)) continue;
                    if (buttons.Count < MaxProbeButtons) buttons.Add(entry);
                    else buttonsTruncated = true;
                }
                else if (el.TryCast<SIDropdown>() is { } dd)
                {
                    var text = NativeGameFlow.ReadButtonText(dd);
                    var ev = NativeGameFlow.DescribeDropdownEvents(dd);
                    var extra = string.Empty;
                    if (ev.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) && dd.m_choices is { Count: > 0 } ch)
                    {
                        var sample = GameActionExecutor.ExtractChoiceText(ch[0]);
                        extra = string.IsNullOrWhiteSpace(sample)
                            ? $"|raw0={BindingAccess.FormatTypedValue(ch[0])}"
                            : $"|opt0={sample}";
                    }
                    var prefix = el.enabledInHierarchy ? string.Empty : "[DISABLED]";
                    var entry = $"{prefix}{(string.IsNullOrWhiteSpace(el.name) ? "SIDropdown" : el.name)}[{text}]({dd.m_choices?.Count ?? 0} choices,{ev}{extra})";
                    if (!seenDd.Add(entry)) continue;
                    if (dropdowns.Count < MaxProbeDropdowns) dropdowns.Add(entry);
                    else dropdownsTruncated = true;
                }
            }

            buttonsTotal = seenBtn.Count;
            dropdownsTotal = seenDd.Count;
        }
        catch { }

        string? logPath = null;
        try
        {
            var candidate = Path.Combine(Paths.BepInExRootPath, "LogOutput.log");
            if (File.Exists(candidate)) logPath = candidate;
        }
        catch { }

        return new UiDiagnosticsProbeSnapshot
        {
            ActiveScreen = flow.ActiveScreen,
            ContinueState = flow.ContinueState,
            MustRespondGrouping = flow.MustRespondGrouping,
            IsProcessing = flow.IsProcessing,
            IsDuringMatch = flow.IsDuringMatch,
            ScreenWidth = Screen.width,
            ScreenHeight = Screen.height,
            ActiveDialog = flow.ActiveDialog,
            VisibleButtons = buttons,
            VisibleDropdowns = dropdowns,
            VisibleButtonsTotal = buttonsTotal,
            VisibleDropdownsTotal = dropdownsTotal,
            VisibleButtonsTruncated = buttonsTruncated,
            VisibleDropdownsTruncated = dropdownsTruncated,
            BepInExLogPath = logPath
        };
    }
}
