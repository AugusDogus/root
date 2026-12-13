using System.Text.Json;
using RootEngineProbe;

internal static class LobbyTests
{
    public static void Run()
    {
        if (MatchLobby.CleanName("Friend\n\t") != "Friend" || MatchLobby.CleanName(new string('x', 100)).Length != 64)
            throw new Exception("Steam names exceeded roster limits");
        if (MatchLobby.CleanName(new string('x', 63) + "🌲") != new string('x', 63))
            throw new Exception("Steam display name split a surrogate pair");
        var directory = SteamFriend.List(new (ulong, string)[]
        {
            (2, "Birch"), (10_001, "  Alder "), (20_001, "alder"), (500, "\n"), (2, "Birch")
        });
        if (directory.Length != 4 || directory.Any(friend => string.IsNullOrWhiteSpace(friend.Name)) ||
            directory.Single(friend => friend.Id == 2).Label != "Birch" ||
            directory.Single(friend => friend.Id == 500).Name != "Steam friend" ||
            directory.Single(friend => friend.Id == 10_001).Label != "Alder · 10001" ||
            directory.Single(friend => friend.Id == 20_001).Label != "alder · 20001")
            throw new Exception("Duplicate or blank Steam names could not be distinguished");
        long now = 0;
        var lobby = new MatchLobby(() => now);
        var factions = new[] { 0, 1, 2, 3, 10, 11 };
        var setup = new MatchSetup { Factions = factions, AI = new AIDifficulty?[] { null, null, null, AIDifficulty.Hard, null, null } };
        lobby.SetName(1, "Friend");
        lobby.SetReady(1, true);
        // Root reports initially configured AI as resigned too.
        var seats = MatchLobby.Parse(JsonSerializer.SerializeToElement(lobby.Status(setup, seat => seat >= 2)));
        if (seats[1].State != "Connected" || !seats[1].Ready || !seats[1].Name.EndsWith("Friend") ||
            seats[2].State != "Resigned" || seats[3].State != "AI · Hard" || seats[4].State != "Clockwork bot") throw new Exception("Incorrect seat status");
        lobby.SetName(1, "Replacement");
        if (lobby.Status(setup, _ => false)[1].Ready) throw new Exception("Replacement inherited another player's readiness");
        now += 15_000;
        if (!lobby.Connected(1)) throw new Exception("Lobby presence expired early");
        now++;
        if (lobby.Connected(1) || lobby.Status(setup, _ => false)[1].State != "Disconnected")
            throw new Exception("Unresponsive lobby guest can still start a game");
        lobby.Touch(1);
        if (!lobby.Connected(1)) throw new Exception("A returning player stayed disconnected");
        lobby.Clear(1);
        if (lobby.Connected(1) || lobby.Status(setup, _ => false)[1].State != "Waiting")
            throw new Exception("Releasing the seat kept its last connection time");
        seats[0] = seats[0] with { Seat = 0 };
        try { MatchLobby.Parse(JsonSerializer.SerializeToElement(seats)); throw new Exception("Invalid seat accepted"); }
        catch (InvalidDataException) { }
        try { MatchLobby.Parse(JsonSerializer.SerializeToElement(new SeatStatus[100])); throw new Exception("Unbounded roster accepted"); }
        catch (InvalidDataException) { }
    }
}
