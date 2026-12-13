using RootEngineProbe;

internal static class SteamSeatTests
{
    public static void Run()
    {
        const ulong first = 0x0110000100000001;
        const ulong second = 0x0110000100000002;
        var tokens = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid().ToString("N")).ToArray();
        var seats = new SteamSeats(tokens, new[] { 2, 4, 6 });
        var sent = 0;
        bool Deliver() { sent++; return true; }
        foreach (var seat in new[] { -1, 0, 1, 3, 5, 7 })
            if (seats.Invite(seat, first, Deliver) != InviteOutcome.Unavailable || seats.Release(seat))
                throw new Exception("Cannot invite or release a host, bot, or missing seat");
        if (seats.Invite(2, 0, Deliver) != InviteOutcome.Unavailable || sent != 0)
            throw new Exception("An invalid invitation reached Steam");
        if (seats.Invite(2, first, () => false) != InviteOutcome.Failed || seats.Owner(2) is not null)
            throw new Exception("An undelivered invitation reserved the seat");
        if (seats.Invite(2, second, Deliver) != InviteOutcome.Sent || seats.Owner(2) != second)
            throw new Exception("Failed invitation prevented sending a new one");
        if (seats.Invite(2, second, () => false) != InviteOutcome.Failed || seats.Owner(2) != second)
            throw new Exception("An unsuccessful resend erased the previous assignment");
        if (seats.Invite(2, first, Deliver) != InviteOutcome.Occupied ||
            seats.Invite(4, second, Deliver) != InviteOutcome.AlreadyInvited || sent != 1)
            throw new Exception("Conflicting invitations must not reach Steam");
        if (seats.Invite(2, second, Deliver) != InviteOutcome.Sent || sent != 2)
            throw new Exception("The same guest should be able to receive a new copy");
        if (seats.Find(tokens[1], first) is not null || seats.Find(tokens[2], first) is not null ||
            seats.Find(tokens[0], first) is not null || seats.Find(null, first) is not null)
            throw new Exception("Unauthorised seat lookup succeeded");
        if (seats.Find(tokens[1], second) != 2 || seats.HasJoined(2))
            throw new Exception("Checking an invitation marked its owner as joined");
        seats.MarkJoined(2, second);
        if (!seats.HasJoined(2) || !seats.Release(2) || seats.Owner(2) is not null ||
            seats.HasJoined(2) || seats.Find(tokens[1], second) is not null || seats.Token(2) == tokens[1])
            throw new Exception("Releasing a seat must forget its old guest and rotate the invitation");
        if (seats.Invite(4, second, Deliver) != InviteOutcome.Sent ||
            seats.Invite(2, first, Deliver) != InviteOutcome.Sent || seats.Find(seats.Token(2), first) != 2)
            throw new Exception("Released seat could not be reassigned");
    }
}
