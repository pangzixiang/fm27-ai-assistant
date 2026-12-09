using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class CaptainChoiceRules
{
    public static string Name(string label)
    {
        var text = label.Trim();
        if (text.StartsWith("已选", StringComparison.Ordinal)) text = text[2..];
        return Regex.Replace(text, @"(?:\s*[（(][^()（）]*[）)])+\s*$", "").Trim();
    }

    public static (CaptainChoice? Choice, string? Error) Find(IReadOnlyList<CaptainChoice> choices, string query)
    {
        var name = Name(query);
        var matches = choices.Where(c => PlayerNameMatching.MatchesExact(c.Name, name)).ToList();
        if (matches.Count == 0)
            matches = choices.Where(c => PlayerNameMatching.MatchesContains(c.Name, name)).ToList();
        if (matches.Count == 0) return (null, $"当前队长候选中没有「{query}」。");
        if (matches.Count > 1) return (null, $"多名队长候选符合「{query}」，请使用完整姓名。");
        var choice = matches[0];
        return choice.Enabled ? (choice, null) : (null, $"FM27 已禁用该队长候选「{choice.Label}」。");
    }
}
