using System.Net.Sockets;
using System.Text.Json;

namespace RootEngineProbe;

// Graphical host owns Steam, while the separate native authority stays on loopback.
internal sealed class SteamHost : IDisposable
{
    private sealed class Peer
    {
        public readonly ulong Identity;
        public readonly SteamChannel Channel;
        public int? Seat;
        public uint LastId;
        public Task<byte[]?>? Pending;
        public Peer(ulong identity, SteamChannel channel) { Identity = identity; Channel = channel; }
    }
    private readonly SteamNative api;
    private readonly SteamSockets sockets;
    private readonly uint listener;
    private readonly int authorityPort;
    private readonly SteamSeats seats;
    private readonly string[] authorityTokens;
    private readonly Func<ulong, string>? names;
    private readonly Dictionary<uint, Peer> peers = new();
    private readonly List<(int? Seat, Task Task)> retiring = new();
    public ulong? Owner(int seat) => seats.Owner(seat);
    public bool HasJoined(int seat) => seats.HasJoined(seat);
    public bool Connected(int seat) => peers.Values.Any(peer => peer.Seat == seat);
    private bool FinishingRequest(int seat) => retiring.Any(item => item.Seat == seat && !item.Task.IsCompleted);
    public bool ReleaseSeat(int seat) => !Connected(seat) && !FinishingRequest(seat) && seats.Release(seat);
    public int VirtualPort { get; }
    public ulong Identity => sockets.Self;
    public int AuthenticatedPeers => peers.Values.Count(peer => peer.Seat is not null);
    public int RejectedPeers { get; private set; }
    public int ConnectionCallbacks { get; private set; }
    public int AcceptedConnections { get; private set; }
    public SteamHost(SteamNative api, int port, string[] tokens, int[]? humanSeats = null, Func<ulong, string>? names = null)
    {
        if (port is < 1 or > 65535 || tokens.Length != 6 || tokens.Distinct().Count() != 6 ||
            tokens.Any(token => !System.Text.RegularExpressions.Regex.IsMatch(token, "\\A[0-9a-f]{32}\\z")))
            throw new InvalidDataException("Invalid private Steam host configuration.");
        this.api = api;
        authorityPort = port;
        seats = new SteamSeats(tokens, humanSeats ?? Enumerable.Range(2, 5));
        authorityTokens = tokens.ToArray();
        this.names = names;
        sockets = new(api);
        VirtualPort = Random.Shared.Next(100, 1000);
        try { listener = sockets.ListenOn(VirtualPort); }
        catch { sockets.Dispose(); throw; }
    }
    public SteamInvitation Invitation(int seat) => new(Identity, VirtualPort, seat, seats.Token(seat));

    public InviteOutcome Invite(int seat, ulong recipient, Func<ulong, SteamInvitation, bool> send)
    {
        if (Connected(seat)) return InviteOutcome.Occupied;
        return seats.Invite(seat, recipient, () => send(recipient, Invitation(seat)));
    }

    public void Tick()
    {
        retiring.RemoveAll(item => item.Task.IsCompleted);
        foreach (var (connection, info) in sockets.Changes())
        {
            ConnectionCallbacks++;
            if (info.ListenSocket == listener && info.State == 1 && !peers.ContainsKey(connection))
            {
                if (info.Remote.Type != 16 || info.Remote.SteamId == 0 || peers.Count >= 5)
                { Reject(connection); continue; }
                try { sockets.AcceptPeer(connection); }
                catch (IOException) { Reject(connection); continue; }
                AcceptedConnections++;
                peers.Add(connection, new(info.Remote.SteamId, new(api, connection, SteamFrames.MaxRequest)));
            }
            if (info.State is 4 or 5) Drop(connection);
        }
        // Connections are added above. On .NET 6, removing a failed peer
        // during enumeration is safe and needs no per-frame array copy.
        foreach (var (connection, peer) in peers)
        {
            try { TickPeer(peer); }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or InvalidOperationException or FormatException or OverflowException)
            { Reject(connection); }
        }
    }
    private void TickPeer(Peer peer)
    {
        if (peer.Channel.TimedOut && (peer.Seat is null || peer.Pending is not null || peer.Channel.Sending))
            throw new IOException("Private Steam peer timed out.");
        if (peer.Pending is { IsCompleted: true } task)
        {
            // A missing reply can follow a committed move. Close only this
            // peer so its recovery path requests a fresh board.
            var reply = task.GetAwaiter().GetResult();
            peer.Pending = null;
            if (reply is null) throw new IOException("The private authority did not finish its reply.");
            peer.Channel.Send(peer.LastId, reply);
        }
        peer.Channel.Flush();
        if (peer.Channel.Receive() is not { } message) return;
        if (peer.Pending is not null || peer.Channel.Sending || message.Id <= peer.LastId)
            throw new InvalidDataException("Overlapping or repeated Steam request.");
        using var document = JsonDocument.Parse(message.Body);
        var request = document.RootElement;
        if (request.ValueKind != JsonValueKind.Object ||
            !request.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String ||
            !request.TryGetProperty("op", out var op) || op.ValueKind != JsonValueKind.String || op.GetString() == "shutdown")
            throw new InvalidDataException("Invalid private Steam request.");
        if (seats.Find(token.GetString(), peer.Identity) is not { } seat ||
            (peer.Seat is { } assigned && assigned != seat) ||
            peers.Values.Any(other => other != peer && other.Seat == seat) ||
            (peer.Seat is null && (op.GetString() != "join" || FinishingRequest(seat))))
            throw new InvalidDataException("Steam seat authentication failed.");
        if (peer.Seat is null)
        {
            seats.MarkJoined(seat, peer.Identity);
            peer.Seat = seat;
        }
        peer.LastId = message.Id;
        peer.Channel.ResetDeadline();
        var forwarded = request.Deserialize<Dictionary<string, JsonElement>>() ?? throw new InvalidDataException("Invalid request.");
        forwarded["token"] = JsonSerializer.SerializeToElement(authorityTokens[seat - 1]);
        if (op.GetString() == "join" && names is not null)
            forwarded["name"] = JsonSerializer.SerializeToElement(MatchLobby.CleanName(names(peer.Identity)));
        var body = JsonSerializer.SerializeToUtf8Bytes(forwarded);
        peer.Pending = Task.Run(() => Exchange(body));
    }
    private byte[]? Exchange(byte[] request)
    {
        try
        {
            return AuthorityWire.Exchange(authorityPort, request);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or SocketException or TimeoutException)
        {
            return null;
        }
    }
    private void Reject(uint connection) { RejectedPeers++; Drop(connection); }
    private void Drop(uint connection)
    {
        if (peers.Remove(connection, out var peer) && peer.Pending is { } task) retiring.Add((peer.Seat, task));
        sockets.Close(connection);
    }
    public void Dispose() { sockets.Dispose(); peers.Clear(); }
}
