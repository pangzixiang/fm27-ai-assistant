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
    public List<int> DisabledNumbers { get; init; } = new();
    public int? MinOffered { get; init; }
    public int? MaxOffered { get; init; }

    public int? NumberFor(string? playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return null;
        var name = playerName.Trim();
        foreach (var (number, owner) in TakenBy)
            if (string.Equals(owner, name, StringComparison.Ordinal)) return number;
        return null;
    }

    public bool TryGetOwner(int number, out string? owner) => TakenBy.TryGetValue(number, out owner);

    public string FormatAvailabilityHint()
    {
        var rangeText = MinOffered is > 0 && MaxOffered is > 0
            ? $"range {MinOffered}..{MaxOffered}"
            : "no range detected";
        var disabledText = DisabledNumbers.Count > 0
            ? $"; restricted/disabled (e.g. GK-only): [{string.Join(", ", DisabledNumbers.Take(10))}]"
            : string.Empty;
        if (FreeNumbers.Count > 0)
        {
            var preview = string.Join(", ", FreeNumbers.Take(15));
            var more = FreeNumbers.Count > 15 ? $", ... (+{FreeNumbers.Count - 15})" : string.Empty;
            return $"{rangeText}, {TakenBy.Count} taken, {FreeNumbers.Count} free ([{preview}{more}]){disabledText}";
        }

        return $"{rangeText}, {TakenBy.Count} taken, 0 free{disabledText}. " +
               "All selectable numbers in this range are already taken; use propose_registration_and_numbers(section=\"shirt_numbers\", operation=\"auto_assign\") or reassign a number from another player first.";
    }
}

public static class ShirtNumberAvailabilityBuilder
{
    public static ShirtNumberAvailability Build(IEnumerable<ShirtNumberChoice>? choices)
    {
        var availability = new ShirtNumberAvailability();
        if (choices is null) return availability;

        var free = new SortedSet<int>();
        var disabled = new SortedSet<int>();
        var taken = new Dictionary<int, string>();
        int? minOffered = null;
        int? maxOffered = null;

        foreach (var choice in choices)
        {
            if (choice?.Number is not { } number || number <= 0) continue;
            minOffered = minOffered is null ? number : Math.Min(minOffered.Value, number);
            maxOffered = maxOffered is null ? number : Math.Max(maxOffered.Value, number);

            if (choice.IsTaken)
            {
                if (!taken.ContainsKey(number)) taken[number] = choice.Owner!;
            }
            else if (choice.IsFree)
            {
                free.Add(number);
            }
            else if (choice.IsDisabled)
            {
                disabled.Add(number);
            }
        }

        // A number that is both listed free and taken is taken: the game disables taken numbers.
        foreach (var number in taken.Keys)
        {
            free.Remove(number);
            disabled.Remove(number);
        }

        // A number that is free in at least one dropdown (e.g. #1 for a GK row) is not globally disabled.
        foreach (var number in free)
            disabled.Remove(number);

        return availability with
        {
            FreeNumbers = free.ToList(),
            TakenBy = taken,
            DisabledNumbers = disabled.ToList(),
            MinOffered = minOffered,
            MaxOffered = maxOffered
        };
    }
}
