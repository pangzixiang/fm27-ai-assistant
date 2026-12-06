using BepInEx;
using FM.UI;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Captures native FM27 game screenshots via UnityEngine.ScreenCapture and collects
/// live Unity UI diagnostic probes for autonomous debugging and issue reporting.
/// </summary>
internal static class NativeScreenshotAndDiagnostics
{
    public static async Task<ScreenshotResultSnapshot> CaptureScreenshotAsync(string filePath, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(filePath))
        {
            try { File.Delete(filePath); } catch { }
        }

        var (header, width, height, started) = await MainThreadDispatcher.RunAsync(() =>
        {
            var h = GameStateReader.CaptureLightHeaderOnMainThread();
            try
            {
                ScreenCapture.CaptureScreenshot(filePath);
                return (h, Screen.width, Screen.height, true);
            }
            catch
            {
                return (h, Screen.width, Screen.height, false);
            }
        }, ct);

        if (!started)
        {
            return new ScreenshotResultSnapshot
            {
                Captured = false,
                FilePath = filePath,
                GameDate = header.CurrentDate,
                ClubName = header.Save.ClubName,
                SaveBranchKey = header.Save.SaveBranchKey,
                ActiveScreen = header.ActiveScreen,
                Error = "Unity ScreenCapture.CaptureScreenshot failed to start."
            };
        }

        // Wait up to 3 seconds for Unity end-of-frame PNG flush
        var deadline = Environment.TickCount64 + 3000;
        long size = 0;
        while (Environment.TickCount64 < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(filePath))
            {
                try
                {
                    using var png = File.OpenRead(filePath);
                    if (png.Length > 0)
                    {
                        size = png.Length;
                        break;
                    }
                }
                catch { }
            }
            await Task.Delay(100, ct);
        }

        return new ScreenshotResultSnapshot
        {
            Captured = size > 0,
            FilePath = filePath,
            SizeBytes = size,
            Width = width,
            Height = height,
            CaptureMethod = "UnityScreenCapture",
            GameDate = header.CurrentDate,
            ClubName = header.Save.ClubName,
            SaveBranchKey = header.Save.SaveBranchKey,
            ActiveScreen = header.ActiveScreen,
            MatchScore = header.Match.IsDuringMatch ? $"{header.Match.HomeTeam} {header.Match.HomeScore}-{header.Match.AwayScore} {header.Match.AwayTeam}" : null,
            MatchMinute = header.Match.IsDuringMatch ? header.Match.Minute : null,
            Error = size > 0 ? null : "Timed out waiting for Unity to flush screenshot PNG."
        };
    }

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
