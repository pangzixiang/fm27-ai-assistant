using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fm27AiAssistant.Core.Config;

public sealed class AssistantConfig
{
    public string BaseUrl { get; set; } = "http://192.168.1.123:18002/v1";
    public string Model { get; set; } = "DeepSeek-V4.1-Flash-1017";
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 45;
    internal int MaxTokens { get; set; }  // Optional output budget for background requests.
    public double Temperature { get; set; } = 0.25;
    public bool EnableThinking { get; set; } = false;
    public string ThinkingMode { get; set; } = "off"; // off | low | medium | high | max
    public int BridgePort { get; set; } = 5727;
    public string PreferredLanguage { get; set; } = "auto"; // auto | zh-CN | en
    public bool AutoRefreshContextOnOpen { get; set; } = true;
    public float HandleTopPx { get; set; } = -1f; // < 0 means auto-center along right edge
    public int RecommendedPromptCount { get; set; } = 3; // 0..8 stage-based recommended conversation starters
    public string AgentMode { get; set; } = "auto";
    public int MaxAgentToolRounds { get; set; } = 6;

    // v0.3.0 proactive advice. Default "all" covers match-day and pre-match/double-gameweek/post-match events.
    public string ProactiveAdviceMode { get; set; } = "all";
    public string ProactiveThinkingMode { get; set; } = "off";
    public int ProactiveCooldownSeconds { get; set; } = 90;
    public int ProactiveFatigueThreshold { get; set; } = 70;
    public bool ProactiveToastEnabled { get; set; } = true;

    // v0.4.0: when enabled, read IGE-gated hidden attributes and exact CA/PA when available.
    // The reader always degrades gracefully when IGE is not installed/enabled.
    public bool EnableIgeReads { get; set; } = true;

    public static readonly string[] ValidThinkingModes = { "off", "low", "medium", "high", "max" };
    public static readonly string[] ValidProactiveAdviceModes = { "off", "match", "all" };

    public static string NormalizeProactiveAdviceMode(string? mode) =>
        (mode ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "off" or "none" or "disabled" => "off",
            "match" or "matchday" or "live" => "match",
            "all" or "on" or "everywhere" => "all",
            _ => "all"
        };

    public static string FormatProactiveAdviceModeLabel(string? mode, bool isEnglish = false) =>
        NormalizeProactiveAdviceMode(mode) switch
        {
            "off" => isEnglish ? "Off" : "关闭",
            "match" => isEnglish ? "Match only" : "仅比赛中",
            _ => isEnglish ? "All stages" : "全阶段"
        };

    [JsonIgnore]
    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);

    [JsonIgnore]
    public string EffectiveThinkingMode
    {
        get
        {
            var normalized = NormalizeThinkingMode(ThinkingMode);
            if (normalized == "off" && EnableThinking)
            {
                return "low";
            }

            return normalized;
        }
    }

    public static string NormalizeThinkingMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return "off";
        }

        return mode.Trim().ToLowerInvariant() switch
        {
            "off" or "none" or "false" or "0" => "off",
            "low" => "low",
            "medium" or "med" => "medium",
            "high" => "high",
            "max" => "max",
            "on" or "true" or "1" => "low",
            _ => "off"
        };
    }

    public static string FormatThinkingModeLabel(string? mode, bool isEnglish = false) =>
        isEnglish
            ? NormalizeThinkingMode(mode) switch
            {
                "off" => "Off",
                "low" => "Low",
                "medium" => "Med",
                "high" => "High",
                "max" => "Max",
                _ => "Off"
            }
            : NormalizeThinkingMode(mode) switch
            {
                "off" => "关闭",
                "low" => "低",
                "medium" => "中",
                "high" => "高",
                "max" => "极高",
                _ => "关闭"
            };

    public string MaskedApiKey()
    {
        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            return string.Empty;
        }

        if (ApiKey.Length <= 8)
        {
            return new string('*', ApiKey.Length);
        }

        return $"{ApiKey[..4]}...{ApiKey[^4..]}";
    }

    public AssistantConfig Clone() => new()
    {
        BaseUrl = BaseUrl,
        Model = Model,
        ApiKey = ApiKey,
        TimeoutSeconds = TimeoutSeconds,
        MaxTokens = MaxTokens,
        Temperature = Temperature,
        EnableThinking = EnableThinking,
        ThinkingMode = EffectiveThinkingMode,
        BridgePort = BridgePort,
        PreferredLanguage = PreferredLanguage,
        AutoRefreshContextOnOpen = AutoRefreshContextOnOpen,
        HandleTopPx = HandleTopPx,
        RecommendedPromptCount = RecommendedPromptCount,
        AgentMode = AgentMode,
        MaxAgentToolRounds = MaxAgentToolRounds,
        ProactiveAdviceMode = NormalizeProactiveAdviceMode(ProactiveAdviceMode),
        ProactiveThinkingMode = NormalizeThinkingMode(ProactiveThinkingMode),
        ProactiveCooldownSeconds = ProactiveCooldownSeconds,
        ProactiveFatigueThreshold = ProactiveFatigueThreshold,
        ProactiveToastEnabled = ProactiveToastEnabled,
        EnableIgeReads = EnableIgeReads
    };

    public AssistantConfig Redacted()
    {
        var copy = Clone();
        copy.ApiKey = MaskedApiKey();
        return copy;
    }

    public static bool IsValidBearerKey(string key) =>
        key.All(character => character is >= '!' and <= '~');

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(BaseUrl) || !Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("API Base URL must be a valid http:// or https:// URL.");
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            errors.Add("Model name must not be empty.");
        }

        if (!IsValidBearerKey(ApiKey?.Trim() ?? string.Empty))
        {
            errors.Add("API Key must use printable ASCII without embedded whitespace.");
        }

        if (TimeoutSeconds is < 3 or > 300)
        {
            errors.Add("TimeoutSeconds must be between 3 and 300.");
        }

        if (BridgePort is < 1024 or > 65535)
        {
            errors.Add("BridgePort must be between 1024 and 65535.");
        }

        if (RecommendedPromptCount is < 0 or > 8)
        {
            errors.Add("推荐对话数量需在 0 到 8 之间。");
        }

        if (AgentMode is not ("auto" or "tools" or "legacy"))
        {
            errors.Add("AgentMode must be auto, tools, or legacy.");
        }

        if (MaxAgentToolRounds is < 1 or > 10)
        {
            errors.Add("MaxAgentToolRounds must be between 1 and 10.");
        }

        ProactiveAdviceMode = NormalizeProactiveAdviceMode(ProactiveAdviceMode);
        ProactiveThinkingMode = NormalizeThinkingMode(ProactiveThinkingMode);
        ProactiveCooldownSeconds = Math.Clamp(ProactiveCooldownSeconds, 15, 600);
        ProactiveFatigueThreshold = Math.Clamp(ProactiveFatigueThreshold, 50, 85);

        return errors;
    }
}

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public string ConfigPath { get; }

    public ConfigStore(string? configPath = null)
    {
        ConfigPath = string.IsNullOrWhiteSpace(configPath) ? DefaultConfigPath() : configPath;
    }

    public static string DefaultDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }

        return Path.Combine(localAppData, "FM27AiAssistant");
    }

    public static string DefaultConfigPath() => Path.Combine(DefaultDataDirectory(), "config.json");

    public AssistantConfig Load()
    {
        var config = new AssistantConfig();
        if (File.Exists(ConfigPath))
        {
            try
            {
                var json = File.ReadAllText(ConfigPath);
                var parsed = JsonSerializer.Deserialize<AssistantConfig>(json, JsonOptions);
                if (parsed is not null)
                {
                    config = parsed;
                }
            }
            catch
            {
                // Corrupt local config falls back to safe defaults without crashing FM27.
            }
        }

        ApplyEnvOverrides(config);
        return config;
    }

    public void Save(AssistantConfig config)
    {
        var dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = ConfigPath + ".tmp";
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, ConfigPath, overwrite: true);
    }

    private static void ApplyEnvOverrides(AssistantConfig config)
    {
        var envUrl = Environment.GetEnvironmentVariable("FM27_AI_BASE_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
        {
            config.BaseUrl = envUrl.Trim();
        }

        var envModel = Environment.GetEnvironmentVariable("FM27_AI_MODEL");
        if (!string.IsNullOrWhiteSpace(envModel))
        {
            config.Model = envModel.Trim();
        }

        var envKey = Environment.GetEnvironmentVariable("FM27_AI_API_KEY");
        if (!string.IsNullOrWhiteSpace(envKey))
        {
            config.ApiKey = envKey.Trim();
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("FM27_AI_BRIDGE_PORT"), out var port) &&
            port is >= 1024 and <= 65535)
        {
            config.BridgePort = port;
        }
    }
}
