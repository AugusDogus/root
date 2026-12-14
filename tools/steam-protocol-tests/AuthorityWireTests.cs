using RootEngineProbe;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

internal static class AuthorityWireTests
{
    private sealed class FragmentedStream(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public int Reads { get; private set; }
        public override int ReadByte() { Reads++; return base.ReadByte(); }
        public override int Read(Span<byte> buffer)
        {
            Reads++;
            return base.Read(buffer[..Math.Min(chunk, buffer.Length)]);
        }
    }

    public static void Run()
    {
        CheckPausedReader();
        var writer = new AuthorityWire.ReplyWriter();
        JsonElement Reply(object value)
        {
            using var stream = new MemoryStream(writer.Encode(value).ToArray());
            var bytes = AuthorityWire.ReadLine(stream, SteamFrames.MaxResponse);
            if (stream.Position != stream.Length || bytes.Length + 1 != stream.Length)
                throw new Exception("Reply escaped its line or leaked a previous message");
            return JsonSerializer.Deserialize<JsonElement>(bytes);
        }
        var maximum = new string('x', SteamFrames.MaxResponse - 3);
        if (Reply(maximum).GetString() != maximum ||
            Reply(maximum + "x").GetProperty("error").GetString() != "SnapshotTooLarge" ||
            Reply(new { text = "a\n🍂" }).GetProperty("text").GetString() != "a\n🍂")
            throw new Exception("Reply writer corrupted the maximum, overflow or escaped response");
        var expected = Encoding.UTF8.GetBytes("Fox 🦊");
        foreach (var chunk in new[] { 1, 3, 5, 64 })
        {
            using var input = new FragmentedStream(Encoding.UTF8.GetBytes("Fox 🦊\nignored"), chunk);
            if (!AuthorityWire.ReadLine(input, expected.Length + 1).SequenceEqual(expected))
                throw new Exception("Fragmented message was corrupted or included data after the newline");
        }
        try
        {
            using var input = new MemoryStream(Encoding.UTF8.GetBytes("1234\n"));
            AuthorityWire.ReadLine(input, 4);
            throw new Exception("Accepted a message without space for its newline");
        }
        catch (InvalidDataException) { }
        try
        {
            using var input = new MemoryStream(expected);
            AuthorityWire.ReadLine(input, 1024);
            throw new Exception("Accepted a partial message");
        }
        catch (EndOfStreamException) { }
        var body = new byte[SteamFrames.MaxResponse];
        body[^1] = (byte)'\n';
        using var snapshot = new FragmentedStream(body, 8192);
        if (AuthorityWire.ReadLine(snapshot, body.Length).Length != body.Length - 1)
            throw new Exception("Largest valid private snapshot was truncated");
        if (snapshot.Reads > body.Length / 8192)
            throw new Exception($"Expected buffered reads for a 4 MiB snapshot. Observed {snapshot.Reads} reads.");
    }

    private static void CheckPausedReader()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Server.SendBufferSize = 8192;
        listener.Start();
        using var inbox = new AuthorityInbox(listener);
        using var paused = new TcpClient { ReceiveBufferSize = 16384, ReceiveTimeout = 5000 };
        using var other = new TcpClient { ReceiveTimeout = 5000 };
        var address = (IPEndPoint)listener.LocalEndpoint;
        var snapshot = new string('p', SteamFrames.MaxResponse - 3);
        var calls = 0;
        (object, bool) Respond(ReadOnlyMemory<byte> line)
        {
            calls++;
            return (line.Span.SequenceEqual("snapshot"u8) ? snapshot : "other seat", true);
        }
        void PumpUntil(Func<bool> done)
        {
            var timer = Stopwatch.StartNew();
            while (!done())
            {
                inbox.Process(Respond);
                if (timer.Elapsed > TimeSpan.FromSeconds(4))
                    throw new Exception("A paused snapshot reader blocked the authority.");
                Thread.Yield();
            }
        }

        paused.Connect(address);
        paused.GetStream().Write("snapshot\n"u8);
        PumpUntil(() => paused.Available > 0);
        other.Connect(address);
        other.GetStream().Write("poll\n"u8);
        PumpUntil(() => other.Available > 0);
        if (JsonSerializer.Deserialize<string>(AuthorityWire.ReadLine(other.GetStream(), 64)) != "other seat")
            throw new Exception("Another seat received the stalled reply.");
        var read = Task.Run(() => AuthorityWire.ReadLine(paused.GetStream(), SteamFrames.MaxResponse));
        PumpUntil(() => read.IsCompleted);
        if (JsonSerializer.Deserialize<string>(read.GetAwaiter().GetResult()) != snapshot || calls != 2)
            throw new Exception("A pending snapshot was damaged or its request ran twice.");
    }
}
