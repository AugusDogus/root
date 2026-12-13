namespace RootEngineProbe;

// Combine the server's roster with the stronger connection and invitation
// information available on the Steam host. Never publish friends' Steam IDs.
internal sealed class HostTable
{
    private readonly PrivateClient client;
    private readonly SteamHost host;
    private readonly SteamInvitations directory;
    internal static readonly bool TestDirectory = Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") != "1" &&
        Environment.GetEnvironmentVariable("ROOT_LAB_MODE") is "steam-online-test" or "steam-menu-test";

    public HostTable(PrivateClient client, SteamHost host, SteamInvitations directory)
    {
        this.client = client;
        this.host = host;
        this.directory = directory;
    }

    public SeatStatus[] Roster() => client.Lobby.Select(WithPresence).ToArray();

    private SeatStatus WithPresence(SeatStatus seat)
    {
        if (seat.Seat == 1 || !client.Setup.IsHumanSeat(seat.Seat - 1) || seat.State == "Resigned") return seat;
        if (host.Connected(seat.Seat)) return seat with { State = "Connected" };
        if (host.Owner(seat.Seat) is null) return seat;
        return seat with { State = host.HasJoined(seat.Seat) ? "Disconnected" : "Invited" };
    }

    public static bool CanInvite(SeatStatus seat) =>
        seat.Seat > 1 && seat.State is "Waiting" or "Invited" or "Disconnected";
    public bool AnyAvailable => client.Lobby.Any(seat => CanInvite(WithPresence(seat)));
    public ulong? Owner(int seat) => host.Owner(seat);
    public bool GuestsPresent()
    {
        // Polls can report a player as connected for 15 seconds after a
        // Steam disconnect. Only the isolated fixture joins via loopback.
        for (var seat = 2; seat <= 6; seat++)
            if (client.Setup.IsHumanSeat(seat - 1) && !host.Connected(seat) &&
                !(TestDirectory && host.Owner(seat) is null)) return false;
        return true;
    }

    public bool Release(int seat)
    {
        if (!Roster().Any(entry => entry.Seat == seat && CanInvite(entry)) || !host.ReleaseSeat(seat)) return false;
        if (client.PendingLobby is not null) client.ReleaseLobbySeat(seat);
        return true;
    }

    public SteamFriend[] Friends()
    {
        // The graphical test client must never enumerate or contact real friends.
        if (TestDirectory) return SteamFriend.List(new (ulong, string)[]
        {
            (1, "Alder"), (2, "Bramble"), (3, "Buckthorn"), (4, "Clover"), (5, "Clover"),
            (6, "Fern <b>Friend</b>"), (7, "Hazel of the impossibly long and winding woodland path")
        });
        return SteamFriend.List(directory.Friends());
    }

    public InviteOutcome Invite(int seat, ulong recipient)
    {
        if (!Roster().Any(entry => entry.Seat == seat && CanInvite(entry))) return InviteOutcome.Unavailable;
        return TestDirectory ? host.Invite(seat, recipient, (id, _) => id > 1) : host.Invite(seat, recipient, directory.Send);
    }

    public static string Message(InviteOutcome result) => result switch
    {
        InviteOutcome.Sent => "Invitation sent. Your friend can join through Steam.",
        InviteOutcome.Failed => "Steam could not send the invitation. Check Steam and try again. No seat assignments changed.",
        InviteOutcome.AlreadyInvited => "That friend already has another seat at this table. Choose a different friend.",
        InviteOutcome.Occupied => "This seat is already taken. Choose an open seat or reassign a disconnected player.",
        _ => "This seat is no longer available. Return to your table and check the other seats."
    };
}
