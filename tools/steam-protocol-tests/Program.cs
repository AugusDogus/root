using System.Buffers.Binary;
using RootEngineProbe;

if (args is ["--lineup-samples"])
{
    LineupSamples.Run();
    return;
}
if (args is ["--profile-save", var file])
{
    SavedMatchTests.Profile(file);
    return;
}

void Check(bool condition, string detail) { if (!condition) throw new Exception(detail); }
void Reject(Action action, string detail)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new Exception(detail);
}
MatchSetupTests.Run();
LineupTests.Run();
SeatHistoryTests.Run();
AuthorityWireTests.Run();
RecoveryTests.Run();
MenuNavigationTests.Run();
LobbyTests.Run();
TablePlayerTests.Run();
PublicTableTests.Run();
SteamSeatTests.Run();
ChatTests.Run();
HistoryInkTests.Run();
HostClockTests.Run();
PrivateSessionTests.Run();
SavedMatchTests.Run();
SupportDiagnosticsTests.Run();
var invite = new SteamInvitation(0x0110000100000001, 501, 6, new string('a', 32));
Check(SteamInvitation.TryParse(invite.Encode(), out var decoded) && decoded == invite, "Invitation round trip");
foreach (var text in new[] { invite.Encode() + "\n", invite.Encode().Replace("22238765", "0"),
    invite.Encode().Replace("root6:6:", "root6:3:"),
    invite.Encode().Replace(":501:", ":0:"), invite.Encode().Replace(":6:", ":1:"),
    invite.Encode().Replace(invite.Host.ToString(), "1"), invite.Encode() + ":extra", "ordinary-root-invite" })
    Check(!SteamInvitation.TryParse(text, out _), "Malformed invitation accepted");
foreach (var length in new[] { 1, SteamFrames.Chunk, SteamFrames.Chunk + 1, SteamFrames.MaxResponse })
{
    var payload = Enumerable.Range(0, length).Select(index => (byte)(index % 251)).ToArray();
    var reader = new SteamFrames.Reader(SteamFrames.MaxResponse);
    for (var offset = 0; offset < length; offset += SteamFrames.Chunk)
    {
        var completed = reader.Push(SteamFrames.Encode(9, payload, offset));
        if (offset + SteamFrames.Chunk < length) Check(completed is null, "Early completion");
        else Check(completed is { Id: 9 } value && value.Body.SequenceEqual(payload), "Payload corruption");
    }
}
var body = new byte[SteamFrames.Chunk + 1];
var first = SteamFrames.Encode(1, body, 0);
var last = SteamFrames.Encode(1, body, SteamFrames.Chunk);
var writer = new SteamFrames.Writer();
writer.Start(1, body);
foreach (var expected in new[] { first, last })
{
    var blocked = writer.Next;
    if (blocked is null || !blocked.SequenceEqual(expected)) throw new Exception("Wrong pending Steam frame");
    for (var retry = 0; retry < 100; retry++)
        Check(ReferenceEquals(blocked, writer.Next), "Buffer pressure rebuilt a pending Steam frame");
    writer.Accept();
}
Check(!writer.Sending && writer.Next is null, "Completed send retained its frame");
writer.Start(2, new byte[] { 1, 2 });
Check(new SteamFrames.Reader(2).Push(writer.Next ?? Array.Empty<byte>()) is { Id: 2, Body.Length: 2 },
    "Frame from a previous message survived into the next send");
var reordered = new SteamFrames.Reader(SteamFrames.MaxResponse);
Reject(() => reordered.Push(last), "Gap accepted");
var duplicate = new SteamFrames.Reader(SteamFrames.MaxResponse);
duplicate.Push(first);
Reject(() => duplicate.Push(first), "Duplicate accepted");
var mixed = new SteamFrames.Reader(SteamFrames.MaxResponse);
mixed.Push(first);
Reject(() => mixed.Push(SteamFrames.Encode(2, body, SteamFrames.Chunk)), "Interleaved response accepted");
var tooLarge = (byte[])first.Clone();
BinaryPrimitives.WriteInt32LittleEndian(tooLarge.AsSpan(8), int.MaxValue);
Reject(() => new SteamFrames.Reader(SteamFrames.MaxRequest).Push(tooLarge), "Oversized allocation accepted");
Reject(() => new SteamFrames.Reader(SteamFrames.MaxRequest).Push(new byte[16]), "Empty frame accepted");
Console.WriteLine("PASS: DLC settings, versioned invitations, bounded history, recovery without move replay, and 4 MiB framing");
