using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>FM position filters use bits, while market rows group several roles under one set of sides.</summary>
public static class RecruitmentSearchRules
{
    private const int ScanLimit = 180;

    public static ulong PositionMask(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        ulong bits = 0;
        foreach (var group in text.ToUpperInvariant().Replace('（', '(').Replace('）', ')')
                     .Split([',', '，', '、'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var direct = group switch
            {
                "GK" or "GOALKEEPER" or "门将" or "守门员" => 1,
                "DR" or "右后卫" => 4,
                "DL" or "左后卫" => 8,
                "DC" or "CB" or "中卫" or "中后卫" => 16,
                "WBR" or "RWB" or "右翼卫" or "右边翼卫" => 32,
                "WBL" or "LWB" or "左翼卫" or "左边翼卫" => 64,
                "DM" or "后腰" or "DEFENSIVE MIDFIELDER" => 128,
                "MR" or "右前卫" => 256,
                "ML" or "左前卫" => 512,
                "MC" or "CM" or "中前卫" => 1024,
                "AMR" or "右边锋" or "RIGHT WINGER" => 2048,
                "AML" or "左边锋" or "LEFT WINGER" => 4096,
                "AMC" or "前腰" => 8192,
                "边锋" or "WINGER" => 2048 | 4096,
                "ST" or "STC" or "STRIKER" or "中锋" or "前锋" => 16384,
                _ => 0
            };
            if (direct != 0)
            {
                bits |= (uint)direct;
                continue;
            }

            // “后卫 (右中), 翼卫 (左)” is DR/DC/WBL. Never borrow a side from another group.
            var split = group.IndexOf('(');
            if (split < 0) split = group.LastIndexOf(' ');
            if (split <= 0) continue;
            var sides = group[(split + 1)..].TrimEnd(')').Trim() switch
            {
                "RIGHT" => "R", "LEFT" => "L", "CENTRE" or "CENTER" => "C",
                var value => value
            };
            if (sides.Length == 0 || sides.Any(c => !"右左中RLC ".Contains(c))) continue;
            bool right = sides.Contains('右') || sides.Contains('R');
            bool left = sides.Contains('左') || sides.Contains('L');
            bool centre = sides.Contains('中') || sides.Contains('C');
            int Direction(int r, int l, int c) => (right ? r : 0) | (left ? l : 0) | (centre ? c : 0);
            foreach (var role in group[..split].Split('/', StringSplitOptions.TrimEntries))
            {
                bits |= (uint)(role switch
                {
                    "后卫" or "D" or "DEFENDER" => Direction(4, 8, 16),
                    "翼卫" or "边翼卫" or "WB" or "WING-BACK" or "WING BACK" => Direction(32, 64, 0),
                    "后腰" or "DM" => Direction(0, 0, 128),
                    "中场" or "M" => Direction(256, 512, 1024),
                    "前腰" or "AM" or "ATTACKING MIDFIELDER" or "WINGER" => Direction(2048, 4096, 8192),
                    "前锋" or "ST" => Direction(0, 0, 16384),
                    _ => 0
                });
            }
        }
        return bits;
    }

    public static bool MatchesPosition(string display, string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested)) return true;
        var mask = PositionMask(requested);
        return mask == 0 ? display.Contains(requested.Trim(), StringComparison.OrdinalIgnoreCase)
            : (PositionMask(display) & mask) != 0;
    }

    // Offsets address native rows, including unknowns and non-matches. Stop at the last
    // returned match, so a local value/age filter cannot silently skip later candidates.
    public static (int Scanned, int? NextOffset) Scan(int count, int offset, int limit,
        Func<int, PlayerSearchResultEntry?> read, Func<PlayerSearchResultEntry, bool> matches,
        List<PlayerSearchResultEntry> rows)
    {
        var selected = new HashSet<int>();
        int cursor = offset;
        while (cursor < count && cursor - offset < ScanLimit && selected.Count < limit)
        {
            var row = read(cursor++);
            if (row is null) continue;
            rows.Add(row);
            if (matches(row)) selected.Add(row.PlayerId);
        }
        return (cursor - offset, cursor < count ? cursor : null);
    }
}
