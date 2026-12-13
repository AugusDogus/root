using RootEngineProbe;
using System.Text;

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
}
