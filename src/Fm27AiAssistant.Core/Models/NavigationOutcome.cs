namespace Fm27AiAssistant.Core.Models;

/// <summary>
/// Result of an explicit navigation: whether FM27 reached the target page, whether the page's controls
/// are readable yet, and which route was used. A page that is open but not ready is not a failure.
/// </summary>
public sealed record NavigationOutcome
{
    public bool Navigated { get; init; }
    public bool PageReady { get; init; }
    public string Route { get; init; } = "none";
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<string> AvailableEntries { get; init; } = Array.Empty<string>();

    public bool IsFailure => !Navigated;

    public static NavigationOutcome Reached(string route, bool pageReady, string message) => new()
    {
        Navigated = true,
        PageReady = pageReady,
        Route = string.IsNullOrWhiteSpace(route) ? "none" : route,
        Message = message ?? string.Empty
    };

    public static NavigationOutcome Failed(string message, IEnumerable<string>? availableEntries = null) => new()
    {
        Navigated = false,
        PageReady = false,
        Route = "none",
        Message = message ?? string.Empty,
        AvailableEntries = (availableEntries ?? Array.Empty<string>())
            .Where(entry => !string.IsNullOrWhiteSpace(entry))
            .ToArray()
    };
}
