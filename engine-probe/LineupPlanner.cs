namespace RootEngineProbe;

internal abstract record LineupSeat
{
    private LineupSeat() { }
    public sealed record Guest : LineupSeat;
    public sealed record Keep(int Faction) : LineupSeat;
    public sealed record Draw(int[] Allowed) : LineupSeat;
}

internal sealed record FactionRule(int Id, int? Reach, int[] Exclusions);
internal sealed record Lineup(int[] Factions, int? Reach);

// Search sets before assigning seats. Eleven regular factions have at most
// 462 six-faction sets, including the ones excluded by reach or by the table.
internal sealed class LineupPlanner
{
    private readonly FactionRule[] pool;
    public int Minimum { get; }

    public LineupPlanner(IEnumerable<FactionRule> pool, int minimum)
    {
        this.pool = pool.ToArray();
        Minimum = minimum;
    }

    public Lineup? Suggest(LineupSeat[] seats, Random random, int[]? previous = null)
    {
        if (seats.Length != 6) throw new ArgumentException("A lineup needs six seats.", nameof(seats));
        var picks = new List<FactionRule>(6);
        var draws = new List<(int Seat, int[] Allowed)>(6);
        var factions = Enumerable.Repeat(4, 6).ToArray();
        for (var seat = 0; seat < seats.Length; seat++)
        {
            if (seats[seat] is LineupSeat.Draw draw) draws.Add((seat, draw.Allowed));
            if (seats[seat] is not LineupSeat.Keep keep) continue;
            var rule = pool.FirstOrDefault(option => option.Id == keep.Faction);
            if (rule is null || !Fits(rule, picks)) return null;
            factions[seat] = rule.Id;
            picks.Add(rule);
        }
        var reserved = picks.Count;
        draws.Sort((first, second) => first.Allowed.Length.CompareTo(second.Allowed.Length));
        var candidates = pool.Where(rule => !MatchSetup.IsClockwork(rule.Id) && Fits(rule, picks)).ToArray();
        for (var index = candidates.Length - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (candidates[index], candidates[other]) = (candidates[other], candidates[index]);
        }

        Lineup? sameSet = null;
        Lineup? unchanged = null;
        var assigned = new bool[6];
        return Complete(0) ?? sameSet ?? unchanged;

        Lineup? Complete(int next)
        {
            if (picks.Count == 6)
            {
                if (picks.Any(rule => rule.Id == 5) && !picks.Any(rule => rule.Id == 3)) return null;
                // Root has no reach rating for Clockwork. Never report an
                // invented sum, or promise the choices of an invited player.
                int? reach = picks.Any(rule => rule.Reach is null) ? null : picks.Sum(rule => rule.Reach);
                if (reach < Minimum) return null;
                return Assign(0, reach);
            }
            for (var i = next; i <= candidates.Length - (6 - picks.Count); i++)
            {
                var option = candidates[i];
                if (!Fits(option, picks)) continue;
                picks.Add(option);
                var result = Complete(i + 1);
                picks.RemoveAt(picks.Count - 1);
                if (result is not null) return result;
            }
            return null;
        }

        Lineup? Assign(int index, int? reach)
        {
            if (index == draws.Count)
            {
                // A second Vagabond must never force a particular guest to
                // choose the first. Guest slots stay unassigned (Invalid).
                if (factions.Contains(5) && !factions.Contains(3)) return null;
                if (factions.Contains(4)) reach = null;
                if (previous is null || draws.Count == 0 || HasNewFaction(factions, previous))
                    return new Lineup(factions.ToArray(), reach);
                // Filters can leave a single legal set. Prefer a new assignment
                // within that set and copy at most one of each fallback.
                if (factions.AsSpan().SequenceEqual(previous))
                    unchanged ??= new Lineup(factions.ToArray(), reach);
                else
                    sameSet ??= new Lineup(factions.ToArray(), reach);
                return null;
            }
            var (seat, allowed) = draws[index];
            for (var i = reserved; i < picks.Count; i++)
            {
                if (assigned[i] || !allowed.Contains(picks[i].Id)) continue;
                factions[seat] = picks[i].Id;
                assigned[i] = true;
                var result = Assign(index + 1, reach);
                assigned[i] = false;
                if (result is not null) return result;
            }
            return null;
        }
    }

    private static bool HasNewFaction(int[] factions, int[] previous)
    {
        foreach (var id in factions)
            if (!previous.Contains(id)) return true;
        return false;
    }

    private static bool Fits(FactionRule option, List<FactionRule> picks) =>
        !picks.Any(existing => option.Id == existing.Id ||
            existing.Exclusions.Contains(option.Id) || option.Exclusions.Contains(existing.Id));
}
