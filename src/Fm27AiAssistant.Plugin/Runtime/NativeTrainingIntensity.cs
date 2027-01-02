using FM.GamePlugin;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class NativeTrainingIntensity
{
    private const int ConditionBandCount = 5;

    public static List<TeamTrainingIntensitySetting> ReadSettings(ref bool newlyBound)
    {
        var settings = new List<TeamTrainingIntensitySetting>();
        for (var band = 0; band < ConditionBandCount; band++)
        {
            if (ReadBand(band, ref newlyBound) is { } item) settings.Add(item.Setting);
        }
        return settings;
    }

    private static (string Path, InteropReference Team, TeamTrainingIntensitySetting Setting)? ReadBand(int band, ref bool newlyBound)
    {
        if (band is < 0 or >= ConditionBandCount) return null;
        var scope = $"fm27ai.g{GameStateReader.PullGen}.teamIntensity.b{band}";
        var teamPath = $"{scope}.training";
        var native = BindingAccess.TryGetOrBindValue("Human.Team.TeamTraining", ref newlyBound);
        if (native?.Get()?.TryCast<TeamTrainingReference>() is not { } team ||
            !BindingAccess.TryCopyNode($"{scope}.human", "Human", ref newlyBound))
        {
            return null;
        }
        if (BindingAccess.ReadNumericValue(BindingAccess.TryGetValue($"{scope}.conditionrange")) != band)
        {
            if (!BindingAccess.TrySetIntNode($"{scope}.conditionrange", band)) return null;
            newlyBound = true;
        }
        if (BindingAccess.TryGetValue(teamPath)?.Pointer != native.Pointer)
        {
            if (!BindingAccess.TrySetNode(teamPath, native)) return null;
            newlyBound = true;
        }

        var setting = BindingAccess.TryGetOrBindValue($"{teamPath}.TrainingIntensitySettingsForConditionRanges", ref newlyBound)
            ?.Get()?.TryCast<DynamicReference>();
        if (setting is null || ReadNumber(setting, "Condition") != band ||
            ReadNumber(setting, "IndividualTrainingIntensity") is not (>= 0 and <= 3) ||
            BindingAccess.TryGetDynamicProperty(setting, "TrainingSelectedIntensity")?.Get()?.TryCast<DynamicReference>() is not { } row ||
            ReadNumber(row, "Condition") != band || ReadNumber(row, "PropertyValue") is not { } level)
        {
            return null;
        }
        BindingAccess.TryGetOrBindValue($"{teamPath}.TrainingIntensities", ref newlyBound);
        var label = BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(row, "DisplayValue"));
        return (teamPath, team, new TeamTrainingIntensitySetting { ConditionBand = band, Level = level, DisplayName = label });
    }

    internal static async Task<GameActionApplyResult> ApplyAsync(ActionStep step, string branch, CancellationToken token)
    {
        var submit = await MainThreadDispatcher.RunAsync(() =>
        {
            var state = GameStateReader.CaptureLightHeaderOnMainThread();
            var bound = false;
            if (state.Save.SaveBranchKey != branch || state.Match.IsDuringMatch || !state.CanApplyWrites ||
                !TryParse(step, out var band, out var level) ||
                ReadBand(band, ref bound) is not { } target || BindingAccess.Interop is not { } interop)
            {
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Failed, Message = "当前无法核对球队训练强度或已离开原存档状态。" };
            }
            if (target.Setting.Level == level)
                return ExistingSettings.Confirmed(target.Setting.DisplayName, "球队训练强度已达到目标。", new
                {
                    conditionBand = target.Setting.ConditionBand, level = target.Setting.Level,
                    displayName = target.Setting.DisplayName
                });

            var values = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue($"{target.Path}.TrainingIntensities", ref bound));
            if (values is not null)
            {
                for (var i = 0; i < values.Count; i++)
                {
                    var choice = values[i];
                    if (choice?.Get()?.TryCast<DynamicReference>() is not { } row ||
                        ReadNumber(row, "Condition") != band || ReadNumber(row, "PropertyValue") != level)
                    {
                        continue;
                    }
                    interop.SendEvent((uint)InteropEventIDs.EventFmxSetTrainingIntensity, target.Team, choice);
                    return new GameActionApplyResult { Submitted = true, ReadbackBefore = target.Setting.DisplayName };
                }
            }
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Failed, ReadbackBefore = target.Setting.DisplayName,
                Message = "FM27 未提供请求的球队训练强度选项。" };
        }, token);

        if (!submit.Submitted) return submit;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Task.Delay(350, token);
            var readback = await MainThreadDispatcher.RunAsync(() =>
            {
                var state = GameStateReader.CaptureLightHeaderOnMainThread();
                var bound = false;
                var setting = state.Save.SaveBranchKey == branch && TryParse(step, out var band, out _)
                    ? ReadBand(band, ref bound)?.Setting : null;
                return Verify(step, setting, submit.ReadbackBefore, submitted: true);
            }, token);
            if (readback.ObservedStatus == VerificationStatus.Applied || attempt == 5) return readback;
        }
        return Verify(step, null, submit.ReadbackBefore, submitted: true);
    }

    internal static GameActionApplyResult Verify(ActionStep step, TeamTrainingIntensitySetting? actual, string? before = null, bool submitted = false)
    {
        var matched = TryParse(step, out var band, out var level) && actual is not null &&
            actual.ConditionBand == band && actual.Level == level;
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"已从球队体况档位 {band} 原生回读确认：{actual!.DisplayName}。" : "尚未回读到请求的球队训练强度。",
            ReadbackBefore = before,
            ReadbackAfter = actual?.DisplayName
        };
    }

    internal static bool TryParse(ActionStep step, out int band, out int level)
    {
        var validBand = int.TryParse(step.Parameters.GetValueOrDefault("conditionBand"), out band);
        var validLevel = int.TryParse(step.Parameters.GetValueOrDefault("level"), out level);
        return validBand && band is >= 0 and < ConditionBandCount && validLevel && level is >= 0 and <= 3;
    }

    private static int? ReadNumber(DynamicReference row, string property) =>
        BindingAccess.ReadNumericValue(BindingAccess.TryGetDynamicProperty(row, property));
}
