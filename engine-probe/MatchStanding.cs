namespace RootEngineProbe;

// Root decides the winners, including shared victories. A dominance player
// has no standing on the VP track, even if their old total is still present.
internal sealed record MatchStanding(int Faction, bool Won, MatchStanding.Finish Result)
{
    public abstract record Finish
    {
        private Finish() { }
        public sealed record Points(int Count) : Finish;
        public sealed record Dominance(string Suit) : Finish;
        public sealed record Coalition(int Partner) : Finish;
        public sealed record Unscored : Finish;
    }

    public string Detail => Result switch
    {
        Finish.Points points => $"{points.Count} VP",
        Finish.Dominance { Suit: "" } => "Dominance",
        Finish.Dominance objective => $"{objective.Suit} dominance",
        Finish.Coalition coalition => $"Coalition with {MatchSetup.FactionName(coalition.Partner)}",
        _ => ""
    };

    public static MatchStanding[] Ordered(IEnumerable<MatchStanding> players) =>
        players.OrderByDescending(player => player.Won)
            .ThenByDescending(player => (player.Result as Finish.Points)?.Count).ToArray();
}
