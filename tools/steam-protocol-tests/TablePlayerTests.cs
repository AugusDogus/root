using System.Text.Json;
using RootEngineProbe;

internal static class TablePlayerTests
{
    public static void Run()
    {
        if (MatchLobby.DisplayName("passandplay.defaultplayer1.name", 5) != "Player 5" ||
            MatchLobby.DisplayName("passandplay.defaultplayer4.name", 6) != "Player 6" ||
            MatchLobby.DisplayName("  ", 2) != "Player 2" ||
            MatchLobby.DisplayName("passandplay.defaultplayer4.name is me", 4) != "passandplay.defaultplayer4.name is me" ||
            MatchLobby.DisplayName("🥾 <Pine>", 3) != "🥾 <Pine>")
            throw new Exception("Only missing names and native local-player placeholders should use the current seat number.");
        var setup = new MatchSetup();
        var seats = setup.Factions.Select((id, index) => new TablePlayer(
            Guid.NewGuid().ToString(), "Same name", id, 7 + index, index is 1 or 3)).ToArray();
        var wire = JsonSerializer.SerializeToElement(seats);
        var first = TablePlayer.Read(wire, setup, Array.Empty<TablePlayer>());
        if (!first.SequenceEqual(seats) || first[0].Progress != "7 VP" || first[1].Progress != "Dominance" ||
            first[3].Progress != "Coalition" || wire[0].EnumerateObject().Count() != 5)
            throw new Exception("Public seat scores or goal changed in transit");
        var drafted = setup with { Factions = setup.Factions.Reverse().ToArray() };
        var updated = seats.Select((seat, i) => seat with { Faction = drafted.Factions[i], Name = "New name" }).ToArray();
        if (!TablePlayer.Read(JsonSerializer.SerializeToElement(updated), drafted, first).SequenceEqual(updated))
            throw new Exception("A faction or display name change replaced a seat");
        void Reject(TablePlayer[] after)
        {
            try { TablePlayer.Read(JsonSerializer.SerializeToElement(after), setup, first); }
            catch (InvalidDataException) { return; }
            throw new Exception("Unexpected table identity or invalid row accepted");
        }
        Reject(seats.Take(5).ToArray());
        Reject(updated);
        Reject(seats.Select((seat, index) => seat with { Account = seats[(index + 1) % 6].Account }).ToArray());
        Reject(seats.Select(seat => seat with { Account = seats[0].Account }).ToArray());
        Reject(seats.Select(seat => seat with { Name = "Two\nlines" }).ToArray());

        var coalition = new MatchStanding(3, true, new MatchStanding.Finish.Coalition(2));
        var partner = new MatchStanding(2, true, new MatchStanding.Finish.Points(30));
        var dominance = new MatchStanding(1, false, new MatchStanding.Finish.Dominance("Fox"));
        var firstPlace = new MatchStanding(0, true, new MatchStanding.Finish.Dominance("Rabbit"));
        var leader = new MatchStanding(6, false, new MatchStanding.Finish.Points(32));
        var other = new MatchStanding(7, false, new MatchStanding.Finish.Points(14));
        var standings = MatchStanding.Ordered(new[] { dominance, leader, coalition, other, partner });
        if (!standings.SequenceEqual(new[] { partner, coalition, leader, other, dominance }) ||
            !coalition.Detail.Contains("Woodland Alliance") || dominance.Detail != "Fox dominance")
            throw new Exception("A coalition winner or a dominance attempt was ranked by points");
        if (MatchStanding.Ordered(new[] { leader, firstPlace })[0] != firstPlace)
            throw new Exception("VP total overrode the actual dominance winner");
        var tied = leader with { Faction = 9 };
        if (!MatchStanding.Ordered(new[] { tied, leader, other }).SequenceEqual(new[] { tied, leader, other }))
            throw new Exception("Tied scores should keep Root's ordering");
    }
}
