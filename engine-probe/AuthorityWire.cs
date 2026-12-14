using System.Net.Sockets;
using System.Buffers;
using System.Text.Json;

namespace RootEngineProbe;

// Each loopback connection carries exactly one newline-terminated request and reply.
internal static class AuthorityWire
{
    // One authority writes replies sequentially. Reuse a UTF-8 buffer for
    // snapshots, including the delimiter in the size check and socket write.
    public sealed class ReplyWriter
    {
        private readonly ArrayBufferWriter<byte> buffer = new();

        // Valid until the next reply. A slow peer must retain its own unsent tail.
        public ReadOnlySpan<byte> Encode(object reply)
        {
            buffer.Clear();
            using (var writer = new Utf8JsonWriter(buffer)) JsonSerializer.Serialize(writer, reply);
            if (buffer.WrittenCount >= SteamFrames.MaxResponse)
            {
                buffer.Clear();
                using var writer = new Utf8JsonWriter(buffer);
                JsonSerializer.Serialize(writer, new { ok = false, error = "SnapshotTooLarge" });
            }
            buffer.GetSpan(1)[0] = (byte)'\n';
            buffer.Advance(1);
            return buffer.WrittenSpan;
        }
    }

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
            if (end >= 0 && output.Length == 0) return buffer[..end].ToArray();
            output.Write(buffer[..(end < 0 ? read : end)]);
            if (end >= 0) return output.ToArray();
        }
        throw new InvalidDataException($"Private message exceeds {maximum} bytes including its newline.");
    }
}
