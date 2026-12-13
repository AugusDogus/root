using System.Text.Json;

namespace RootEngineProbe;

// A version covers the three public fields together. Each client still gets
// its own messages, choices and clock on every poll, even on a cache hit.
internal sealed record PublicTable(long Version, MatchSetup Setup, TablePlayer[] Players, SeatStatus[] Seats)
{
    public static PublicTable Publish(PublicTable? previous, MatchSetup setup, TablePlayer[] players, SeatStatus[] seats)
    {
        if (previous is not null && previous.Setup.SameSettings(setup) &&
            previous.Players.AsSpan().SequenceEqual(players) && previous.Seats.AsSpan().SequenceEqual(seats))
            return previous;
        return new(checked((previous?.Version ?? 0) + 1), setup, players, seats);
    }

    public bool Acknowledged(JsonElement request, bool reset) => !reset && Version > 0 &&
        request.TryGetProperty("tableVersion", out var field) && field.ValueKind == JsonValueKind.Number &&
        field.TryGetInt64(out var version) && version == Version;

    public static PublicTable Read(JsonElement reply, PublicTable? previous, bool reset)
    {
        const string invalid = "The host returned incomplete table details. Reconnect to refresh the match.";
        long version = 0;
        if (reply.TryGetProperty("tableVersion", out var field) &&
            (field.ValueKind != JsonValueKind.Number || !field.TryGetInt64(out version) || version <= 0))
            throw new InvalidDataException(invalid);
        if (!reply.TryGetProperty("setup", out var settings) || !reply.TryGetProperty("roster", out var roster) ||
            !reply.TryGetProperty("lobby", out var lobby)) throw new InvalidDataException(invalid);
        if (settings.ValueKind == JsonValueKind.Null && roster.ValueKind == JsonValueKind.Null &&
            lobby.ValueKind == JsonValueKind.Null && !reset && version != 0 && previous?.Version == version)
            return previous;
        if (settings.ValueKind != JsonValueKind.Object) throw new InvalidDataException(invalid);
        var setup = MatchSetup.Parse(settings);
        var players = TablePlayer.Read(roster, setup, previous?.Players ?? Array.Empty<TablePlayer>());
        return new(version, setup, players, MatchLobby.Parse(lobby));
    }
}
