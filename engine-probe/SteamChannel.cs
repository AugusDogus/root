using System.Diagnostics;

namespace RootEngineProbe;

internal sealed class SteamChannel
{
    private readonly SteamNative api;
    private readonly uint connection;
    private readonly SteamFrames.Reader reader;
    private readonly SteamFrames.Writer writer = new();
    private readonly Stopwatch deadline = Stopwatch.StartNew();
    public bool Sending => writer.Sending;
    public bool TimedOut => deadline.Elapsed > TimeSpan.FromSeconds(30);
    public SteamChannel(SteamNative api, uint connection, int receiveLimit)
    { this.api = api; this.connection = connection; reader = new(receiveLimit); }
    public void ResetDeadline() => deadline.Restart();
    public void Send(uint id, byte[] body) => writer.Start(id, body);
    public void Flush()
    {
        for (var step = 0; step < 8 && writer.Next is { } frame; step++)
        {
            var result = api.SendReliable(connection, frame);
            if (result == 25) return; // SDK send buffer full, no bytes accepted.
            if (result != 1) throw new IOException($"Steam send failed with result {result}. Rejoin before retrying a move.");
            writer.Accept();
        }
    }
    public (uint Id, byte[] Body)? Receive()
    {
        for (var step = 0; step < 8; step++)
        {
            var frame = api.ReceiveOne(connection);
            if (frame is null) break;
            if (reader.Push(frame) is { } message) return message;
        }
        return null;
    }
}
