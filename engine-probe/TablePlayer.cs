using System.Text.Json;
using System.Text.Json.Serialization;

namespace RootEngineProbe;

// Seat order is stable across snapshots. Turn order, entities and factions can
// change during the draft, so only the private match account identifies a row.
internal sealed record TablePlayer(
    [property: JsonPropertyName("account")] string Account,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("faction")] int Faction,
    [property: JsonPropertyName("score")] int? Score,
    [property: JsonPropertyName("dominance")] bool Dominance)
{
    [JsonIgnore] public string FactionName => MatchSetup.FactionName(Faction);
    [JsonIgnore] public string Progress => (Faction, Dominance, Score) switch
    {
        (4, _, _) => "Drafting",
        (3 or 5, true, _) => "Coalition",
        (_, true, _) => "Dominance",
        (_, _, { } points) => $"{points} VP",
        _ => ""
    };

    public static TablePlayer[] Read(JsonElement roster, MatchSetup setup, TablePlayer[] previous)
    {
        if (roster.ValueKind != JsonValueKind.Array || roster.GetArrayLength() != 6)
            throw new InvalidDataException("The host did not return six players. Rejoin the match.");
        var players = roster.Deserialize<TablePlayer[]>() ?? throw new InvalidDataException("Missing table roster.");
        var accounts = new HashSet<Guid>();
        for (var i = 0; i < players.Length; i++)
        {
            if (players[i] is not { } player || !roster[i].TryGetProperty("faction", out _) ||
                player.Faction != setup.Factions[i] || !Guid.TryParse(player.Account, out var id) || id == Guid.Empty ||
                !accounts.Add(id) || player.Name is null || MatchLobby.CleanName(player.Name) != player.Name)
                throw new InvalidDataException($"Seat {i + 1} has inconsistent player information. Rejoin the match.");
            if (previous.Length != 0 && previous[i].Account != player.Account)
                throw new InvalidDataException("This table's player identities changed. Leave the match and ask the host for a new invitation.");
        }
        return players;
    }
}
