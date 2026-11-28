namespace Fm27AiAssistant.Core.Localization;

public static class AssistantLanguage
{
    public const string Auto = "auto";
    public const string Chinese = "zh-CN";
    public const string English = "en";

    public static string Normalize(string? preferred)
    {
        if (string.IsNullOrWhiteSpace(preferred))
        {
            return Auto;
        }

        var v = preferred.Trim().ToLowerInvariant();
        if (v is "en" or "en-us" or "en-gb" or "english")
        {
            return English;
        }

        if (v is "zh" or "zh-cn" or "zh-hans" or "schinese" or "chinese")
        {
            return Chinese;
        }

        return Auto;
    }

    /// <summary>
    /// Resolves whether English should be used, following FM27's live language when PreferredLanguage is "auto".
    /// </summary>
    public static bool IsEnglish(string? preferredLanguage, string? gameLanguage)
    {
        var pref = Normalize(preferredLanguage);
        if (pref == English)
        {
            return true;
        }

        if (pref == Chinese)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(gameLanguage))
        {
            return false;
        }

        var g = gameLanguage.Trim().ToLowerInvariant();
        if (g.Contains("chinese") || g.Contains("schinese") || g.Contains("tchinese") || g.StartsWith("zh"))
        {
            return false;
        }

        return true;
    }

    public static string FormatLanguageLabel(string? code, bool isEnglishUi) => Normalize(code) switch
    {
        English => "English",
        Chinese => "简体中文",
        _ => isEnglishUi ? "Auto (Follow FM27)" : "自动 (跟随游戏)"
    };
}
