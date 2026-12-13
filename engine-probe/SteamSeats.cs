namespace RootEngineProbe;

internal enum InviteOutcome { Sent, Failed, Unavailable, Occupied, AlreadyInvited }

// Only the host sees Steam identities. Public seat numbers start at one.
// All mutations and the synchronous Steam invite callback run on Unity's thread.
internal sealed class SteamSeats
{
    private sealed record Seat(string Token, ulong? Owner = null, bool Joined = false);
    private readonly Dictionary<int, Seat> seats;

    public SteamSeats(string[] tokens, IEnumerable<int> guests)
    {
        seats = guests.ToDictionary(number => number, number => number is >= 2 and <= 6
            ? new Seat(tokens[number - 1]) : throw new ArgumentOutOfRangeException(nameof(guests)));
    }

    public string Token(int number) => seats.TryGetValue(number, out var seat)
        ? seat.Token : throw new ArgumentOutOfRangeException(nameof(number));
    public ulong? Owner(int number) => seats.GetValueOrDefault(number)?.Owner;
    public bool HasJoined(int number) => seats.GetValueOrDefault(number)?.Joined == true;

    public InviteOutcome Invite(int number, ulong recipient, Func<bool> deliver)
    {
        if (recipient == 0 || !seats.TryGetValue(number, out var seat)) return InviteOutcome.Unavailable;
        if (seat.Owner is { } owner && owner != recipient) return InviteOutcome.Occupied;
        if (seats.Any(pair => pair.Key != number && pair.Value.Owner == recipient)) return InviteOutcome.AlreadyInvited;
        // A failed send must neither reserve a new seat nor void an earlier invite.
        if (!deliver()) return InviteOutcome.Failed;
        seats[number] = seat with { Owner = recipient };
        return InviteOutcome.Sent;
    }

    public int? Find(string? token, ulong identity)
    {
        if (identity == 0) return null;
        foreach (var (number, seat) in seats)
            if (seat.Token == token && (seat.Owner is null || seat.Owner == identity)) return number;
        return null;
    }

    public void MarkJoined(int number, ulong identity)
    {
        var seat = seats[number];
        if (identity == 0 || seat.Owner is { } owner && owner != identity)
            throw new InvalidDataException("The Steam invitation belongs to another player.");
        if (!seat.Joined) seats[number] = seat with { Owner = identity, Joined = true };
    }

    public bool Release(int number)
    {
        if (!seats.ContainsKey(number)) return false;
        seats[number] = new Seat(Guid.NewGuid().ToString("N"));
        return true;
    }
}
