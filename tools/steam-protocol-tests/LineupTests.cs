using RootEngineProbe;
using static RootEngineProbe.LineupSeat;

internal static class LineupTests
{
    internal static FactionRule[] Rules()
    {
        var reach = new Dictionary<int, int>
        {
            [0] = 10, [1] = 7, [2] = 3, [3] = 5, [5] = 2, [6] = 2, [7] = 5,
            [8] = 8, [9] = 3, [14] = 9, [15] = 8
        };
        return reach.Select(pair => new FactionRule(pair.Key, pair.Value,
            pair.Key == 0 ? new[] { 10 } : Array.Empty<int>())).Append(new(10, null, new[] { 0 })).ToArray();
    }

    public static void Run()
    {
        var rules = Rules();
        var reach = rules.Where(rule => rule.Reach.HasValue).ToDictionary(rule => rule.Id, rule => rule.Reach.GetValueOrDefault());
        var available = reach.Keys.ToArray();
        var planner = new LineupPlanner(rules, 28);
        var random = new Random(2701);
        var draw = new Draw(available);
        var full = Enumerable.Repeat<LineupSeat>(draw, 6).ToArray();
        var previous = Array.Empty<int>();
        var variety = new HashSet<string>();
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var proposal = planner.Suggest(full, random, previous) ?? throw new Exception("A balanced six-player lineup exists");
            var chosen = proposal.Factions;
            if (chosen.Length != 6 || chosen.Distinct().Count() != 6 || !chosen.All(available.Contains) ||
                chosen.Contains(5) && !chosen.Contains(3) || proposal.Reach != chosen.Sum(id => reach[id]) ||
                proposal.Reach < 28 || chosen.OrderBy(id => id).SequenceEqual(previous.OrderBy(id => id)))
                throw new Exception("Shuffle repeated a lineup or broke Root's faction constraints");
            variety.Add(string.Join(',', chosen.OrderBy(id => id)));
            previous = chosen;
        }
        if (variety.Count < 80) throw new Exception("Random lineups cluster around the same few factions");

        var only = new[] { 0, 1, 2, 3, 5, 8 };
        var restricted = new LineupPlanner(rules.Where(rule => only.Contains(rule.Id)), 28);
        var pairs = only.Select(id => (LineupSeat)new Keep(id)).ToArray();
        var locked = restricted.Suggest(pairs, random, only);
        if (locked is null || !locked.Factions.SequenceEqual(only))
            throw new Exception("A legal locked table should still be applicable");
        pairs[0] = pairs[1] = draw;
        var last = only;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var swapped = restricted.Suggest(pairs, random, last);
            if (swapped is null || swapped.Factions[0] != last[1] || swapped.Factions[1] != last[0] ||
                !swapped.Factions.Skip(2).SequenceEqual(only.Skip(2)))
                throw new Exception("With just one compatible set, Shuffle should still rotate unlocked factions");
            last = swapped.Factions;
        }
        pairs[0] = new Draw(new[] { 0 });
        if (restricted.Suggest(pairs, random, only) is not { } fixedPair || !fixedPair.Factions.SequenceEqual(only))
            throw new Exception("A forced choice disappeared during Shuffle");

        var mixed = new LineupSeat[] { new Keep(1), new Guest(), new Guest(), new Draw(new[] { 2, 8 }),
            new Draw(new[] { 2 }), new Keep(10) };
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var lineup = planner.Suggest(mixed, random);
            if (lineup is null || !lineup.Factions.SequenceEqual(new[] { 1, 4, 4, 8, 2, 10 }) || lineup.Reach is not null)
                throw new Exception("A reshuffle changed a guest, a protected selection, or a Clockwork seat");
        }
        mixed[3] = new Draw(new[] { 0 });
        if (planner.Suggest(mixed, random) is not null) throw new Exception("Mechanical Marquise conflict accepted");
        mixed[3] = new Draw(new[] { 5 });
        if (planner.Suggest(mixed, random) is not null) throw new Exception("A guest was forced to play Vagabond");
        mixed[3] = new Draw(new[] { 2 });
        if (planner.Suggest(mixed, random) is not null) throw new Exception("Two seats claimed one faction");
        mixed[3] = new Draw(Array.Empty<int>());
        if (planner.Suggest(mixed, random) is not null) throw new Exception("An empty faction filter was silently ignored");
        mixed[3] = new Keep(1);
        if (planner.Suggest(mixed, random) is not null) throw new Exception("Duplicate locked seats accepted");
        if (new LineupPlanner(rules.Take(5), 28).Suggest(full, random) is not null)
            throw new Exception("A sixth faction was invented");
        var below = new LineupPlanner(rules.Where(rule => new[] { 2, 3, 5, 6, 7, 9 }.Contains(rule.Id)), 28);
        if (below.Suggest(full, random) is not null) throw new Exception("Suggested a table below the minimum reach");
    }
}
