namespace Fm27AiAssistant.Core.Models;

/// <summary>
/// One option of FM27's squad-number dropdown, as shown on the Squad Numbers page.
/// The native label is "-" for no number, a bare number for a free number, and "N. Player" for a taken number.
/// </summary>
public sealed record ShirtNumberChoice
{
    public int? Number { get; init; }
    public string? Owner { get; init; }
    public bool IsNone { get; init; }
    public bool IsDisabled { get; init; }

    public bool IsTaken => Number is > 0 && !string.IsNullOrEmpty(Owner);
    public bool IsFree => Number is > 0 && !IsNone && string.IsNullOrEmpty(Owner) && !IsDisabled;
}

public static class ShirtNumberChoiceParser
{
    /// <summary>
    /// Parses a native dropdown label. Anything that is not "-" or a number is reported as none so an
    /// unexpected label can never be mistaken for a selectable number.
    /// </summary>
    public static ShirtNumberChoice Parse(string? text, bool disabled = false)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed == "-")
            return new ShirtNumberChoice { IsNone = true, IsDisabled = disabled };

        var separator = trimmed.IndexOf('.');
        var head = (separator < 0 ? trimmed : trimmed[..separator]).Trim();
        if (!int.TryParse(head, out var number) || number <= 0)
            return new ShirtNumberChoice { IsNone = true, IsDisabled = disabled };

        var owner = separator < 0 ? null : trimmed[(separator + 1)..].Trim();
        return new ShirtNumberChoice
        {
            Number = number,
            Owner = string.IsNullOrEmpty(owner) ? null : owner,
            IsDisabled = disabled
        };
    }
}

public sealed record ShirtNumberAvailability
{
    public List<int> FreeNumbers { get; init; } = new();
    public Dictionary<int, string> TakenBy { get; init; } = new();

    public int? NumberFor(string? playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return null;
        var name = playerName.Trim();
        foreach (var (number, owner) in TakenBy)
            if (string.Equals(owner, name, StringComparison.Ordinal)) return number;
        return null;
    }

    public bool TryGetOwner(int number, out string? owner) => TakenBy.TryGetValue(number, out owner);
}

public static class ShirtNumberAvailabilityBuilder
{
    public static ShirtNumberAvailability Build(IEnumerable<ShirtNumberChoice>? choices)
    {
        var availability = new ShirtNumberAvailability();
        if (choices is null) return availability;

        var free = new SortedSet<int>();
        var taken = new Dictionary<int, string>();
        foreach (var choice in choices)
        {
            if (choice?.Number is not { } number || number <= 0) continue;
            if (choice.IsTaken)
            {
                if (!taken.ContainsKey(number)) taken[number] = choice.Owner!;
            }
            else if (choice.IsFree)
            {
                free.Add(number);
            }
        }

        // A number that is both listed free and taken is taken: the game disables taken numbers.
        foreach (var number in taken.Keys) free.Remove(number);
        return availability with
        {
            FreeNumbers = free.ToList(),
            TakenBy = taken
        };
    }
}
