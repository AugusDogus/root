using System.Net.Sockets;

namespace RootEngineProbe;

// Each loopback connection carries exactly one newline-terminated request and reply.
internal static class AuthorityWire
{
    public static byte[] Exchange(int port, byte[] request)
    {
        if (request.Length >= SteamFrames.MaxRequest)
            throw new InvalidDataException("The private request exceeds 64 KiB including its newline.");
        using var client = new TcpClient { NoDelay = true };
        client.ConnectAsync("127.0.0.1", port).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        client.ReceiveTimeout = 5000;
        client.SendTimeout = 5000;
        using var stream = client.GetStream();
        stream.Write(request);
        stream.WriteByte((byte)'\n');
        return ReadLine(stream, SteamFrames.MaxResponse);
    }

    public static byte[] ReadLine(Stream stream, int maximum)
    {
        Span<byte> buffer = stackalloc byte[8192];
        using var output = new MemoryStream();
        while (output.Length < maximum)
        {
            var read = stream.Read(buffer[..Math.Min(buffer.Length, maximum - (int)output.Length)]);
            if (read == 0) throw new EndOfStreamException("Private connection closed before the message ended.");
            var end = buffer[..read].IndexOf((byte)'\n');
            output.Write(buffer[..(end < 0 ? read : end)]);
            if (end >= 0) return output.ToArray();
        }
        throw new InvalidDataException($"Private message exceeds {maximum} bytes including its newline.");
    }
}
