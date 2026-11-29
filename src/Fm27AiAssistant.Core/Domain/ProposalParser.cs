using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class ProposalParser
{
    private static readonly Regex BlockRegex = new(
        @"```fm27-proposals\s*(?<json>\[[\s\S]*?\])\s*```",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: true) }
    };

    public static (string CleanReplyText, List<ActionProposal> Proposals) Extract(string rawReply, GameSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(rawReply))
        {
            return (string.Empty, new List<ActionProposal>());
        }

        var proposals = new List<ActionProposal>();
        var matches = BlockRegex.Matches(rawReply);

        foreach (Match match in matches)
        {
            var json = match.Groups["json"].Value;
            try
            {
                var parsed = JsonSerializer.Deserialize<List<RawProposalDto>>(json, JsonOptions);
                if (parsed is null)
                {
                    continue;
                }

                foreach (var dto in parsed)
                {
                    if (dto.Steps is null || dto.Steps.Count == 0)
                    {
                        continue;
                    }

                    var steps = dto.Steps.Select(s => new ActionStep
                    {
                        Kind = s.Kind,
                        Title = string.IsNullOrWhiteSpace(s.Title) ? s.Kind.ToString() : s.Title,
                        Parameters = s.Parameters is not null
                            ? new Dictionary<string, string>(s.Parameters, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        Diff = s.Diff ?? new ActionDiffItem
                        {
                            Target = dto.Category ?? "FM27",
                            Field = s.Title ?? s.Kind.ToString(),
                            Before = "当前设置",
                            After = "拟改设置",
                            Reason = dto.Rationale ?? string.Empty
                        },
                        RequiresDuringMatch = s.RequiresDuringMatch || s.Kind is AssistantActionKind.ToggleTeamTacticalTweak or AssistantActionKind.TogglePlayerTacticalTweak or AssistantActionKind.MakeMatchSubstitution,
                        RequiresOutsideMatch = s.RequiresOutsideMatch || s.Kind is AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining
                            or AssistantActionKind.ApplyTeamTrainingIntensity,
                        TargetPlayerId = s.TargetPlayerId
                    }).ToList();

                    proposals.Add(new ActionProposal
                    {
                        SaveBranchKey = snapshot.Save.SaveBranchKey,
                        Category = string.IsNullOrWhiteSpace(dto.Category) ? "General" : dto.Category,
                        Title = string.IsNullOrWhiteSpace(dto.Title) ? "建议调整" : dto.Title,
                        Rationale = dto.Rationale ?? string.Empty,
                        ExpectedMatchFingerprint = snapshot.Match.IsDuringMatch ? snapshot.Match.StateFingerprint : null,
                        ProposedAtMatchMinute = snapshot.Match.IsDuringMatch ? snapshot.Match.Minute : null,
                        ProposedAtScore = snapshot.Match.IsDuringMatch ? $"{snapshot.Match.HomeScore}-{snapshot.Match.AwayScore}" : null,
                        Steps = steps,
                        EvidenceNotes = dto.EvidenceNotes ?? new List<string>(),
                        MissingDataNotes = dto.MissingDataNotes ?? new List<string>(),
                        PreApplyWarnings = dto.PreApplyWarnings ?? new List<string>()
                    });
                }
            }
            catch
            {
                // Ignore malformed JSON blocks safely without failing the natural-language answer.
            }
        }

        var cleanText = BlockRegex.Replace(rawReply, string.Empty).Trim();
        return (cleanText, proposals);
    }

    private sealed class RawProposalDto
    {
        public string? Category { get; set; }
        public string? Title { get; set; }
        public string? Rationale { get; set; }
        public List<RawStepDto>? Steps { get; set; }
        public List<string>? EvidenceNotes { get; set; }
        public List<string>? MissingDataNotes { get; set; }
        public List<string>? PreApplyWarnings { get; set; }
    }

    private sealed class RawStepDto
    {
        public AssistantActionKind Kind { get; set; }
        public string? Title { get; set; }
        public Dictionary<string, string>? Parameters { get; set; }
        public ActionDiffItem? Diff { get; set; }
        public bool RequiresDuringMatch { get; set; }
        public bool RequiresOutsideMatch { get; set; }
        public int? TargetPlayerId { get; set; }
    }
}
