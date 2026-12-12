using System.Globalization;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class IgeFieldRules
{
    public static (int? Min, int? Max) Limits(string? hint, bool reputation, bool attribute)
    {
        if (reputation) return (1, 10000);
        if (attribute) return (1, 20);
        var match = Regex.Match(hint ?? "", @"^\s*(-?[\d,]+)\s*(?:到|至|to)\s*(-?[\d,]+)(?:之间|\.|\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (match.Success && int.TryParse(match.Groups[1].Value.Replace(",", ""), out var lo) &&
            int.TryParse(match.Groups[2].Value.Replace(",", ""), out var hi) && hi >= lo)
            return (lo, hi);
        return (null, null);
    }

    public static bool Accepts(IgeFieldEntry field, string op, string value) => op switch
    {
        "set_field" when field.Kind == "number" => long.TryParse(value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var number) && !(number < field.Minimum || number > field.Maximum),
        "set_field" => field.Kind == "text",
        "toggle" => field.Kind == "checkbox" && bool.TryParse(value, out _),
        "select_option" => field.Kind == "dropdown" && value.Length != 0 &&
            field.Choices?.Count(option => option.Equals(value, StringComparison.OrdinalIgnoreCase)) == 1,
        _ => false
    };

    public static bool Matches(string operation, string kind) => operation switch
    {
        "toggle" => kind == "checkbox",
        "set_field" => kind is "number" or "text",
        "select_option" => kind == "dropdown",
        _ => false
    };
}
