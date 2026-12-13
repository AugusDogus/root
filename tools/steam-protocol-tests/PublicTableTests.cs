using System.Text.Json;
using RootEngineProbe;

internal static class PublicTableTests
{
    public static void Run()
    {
        var setup = new MatchSetup();
        var players = setup.Factions.Select(faction =>
            new TablePlayer(Guid.NewGuid().ToString(), "Player", faction, 0, false)).ToArray();
        var clock = 100L;
        var room = new MatchLobby(() => clock);
        room.Touch(3);
        var seats = room.Status(setup, _ => false);
        var first = PublicTable.Publish(null, setup, players, seats);
        var same = PublicTable.Publish(first, setup, players.ToArray(), room.Status(setup, _ => false));
        var known = JsonSerializer.SerializeToElement(new { tableVersion = first.Version });
        if (first.Version <= 0 || !ReferenceEquals(first, same) || !first.Acknowledged(known, false)
            || first.Acknowledged(known, true) || first.Acknowledged(JsonSerializer.SerializeToElement(new { }), false))
            throw new Exception("Only an exact acknowledgement on an incremental poll can reuse a public table.");
        var rebuilt = MatchSetup.Parse(JsonSerializer.SerializeToElement(setup));
        if (!ReferenceEquals(first, PublicTable.Publish(first, rebuilt, players, seats)))
            throw new Exception("Re-reading the same public settings after a private event changed the table version.");

        void Changed(PublicTable update)
        {
            if (update.Version <= first.Version || update.Acknowledged(known, false))
                throw new Exception("Changed public information reused an old version.");
        }
        clock += 15_001;
        Changed(PublicTable.Publish(first, setup, players, room.Status(setup, _ => false)));
        Changed(PublicTable.Publish(first, setup, players, room.Status(setup, i => i == 4)));
        Changed(PublicTable.Publish(first, setup with { Deck = 1 }, players, seats));
        var traits = setup.BotTraits.ToArray();
        traits[1] = new[] { 1, 3 };
        Changed(PublicTable.Publish(first, setup with { BotTraits = traits }, players, seats));
        foreach (var player in new[] { players[2] with { Dominance = true }, players[2] with { Score = 1 },
                                        players[2] with { Name = "Changed" } })
        {
            var updated = players.ToArray();
            updated[2] = player;
            Changed(PublicTable.Publish(first, setup, updated, seats));
        }
        var full = JsonSerializer.SerializeToElement(new { tableVersion = first.Version, setup, roster = players, lobby = seats });
        var previous = PublicTable.Read(full, null, false);
        var omitted = JsonSerializer.SerializeToElement(new { tableVersion = first.Version, setup = (MatchSetup?)null,
            roster = (TablePlayer[]?)null, lobby = (SeatStatus[]?)null });
        if (!ReferenceEquals(previous, PublicTable.Read(omitted, previous, false)))
            throw new Exception("Unchanged polls must reuse validated public details.");
        void Reject(JsonElement body, PublicTable? baseline, bool reset)
        {
            try { PublicTable.Read(body, baseline, reset); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid or incomplete public table accepted.");
        }
        Reject(omitted, null, false);
        Reject(omitted, previous, true);
        Reject(omitted, previous with { Version = 0 }, false);
        Reject(known, previous, false);
        Reject(JsonSerializer.SerializeToElement(new { tableVersion = first.Version, setup, lobby = seats,
            roster = (TablePlayer[]?)null }), previous, false);
        var legacy = JsonSerializer.SerializeToElement(new { setup, roster = players, lobby = seats });
        if (PublicTable.Read(legacy, null, false).Version != 0)
            throw new Exception("A complete response without version cannot be acknowledged.");
        var draft = setup with { Factions = setup.Factions.Reverse().ToArray() };
        var after = players.Select((player, index) => player with { Faction = draft.Factions[index] }).ToArray();
        var drafted = JsonSerializer.SerializeToElement(new { tableVersion = 2, setup = draft, roster = after, lobby = seats });
        var fresh = PublicTable.Read(drafted, previous, false);
        if (!fresh.Players.SequenceEqual(after)) throw new Exception("Drafted factions were stale.");
        Reject(omitted, fresh, false);
    }
}
