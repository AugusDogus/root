using System.Buffers;
using System.Net.Sockets;

namespace RootEngineProbe;

// Unity owns the match. A partial request or a peer that stops reading its
// snapshot must leave Update free to advance the other seats, timers and AI.
internal sealed class AuthorityInbox : IDisposable
{
    private sealed class Request
    {
        public readonly Socket Socket;
        public readonly long Deadline = Environment.TickCount64 + 3000;
        public readonly ArrayBufferWriter<byte> Data = new();

        public Request(Socket socket) => Socket = socket;
    }

    private readonly Queue<Request> waiting = new();
    private readonly Queue<(Socket Socket, ReadOnlyMemory<byte> Tail, long Deadline)> pending = new();
    private readonly AuthorityWire.ReplyWriter writer = new();
    private readonly TcpListener listener;
    public AuthorityInbox(TcpListener listener) => this.listener = listener;

    // Process at most one complete line per call. A true result allows
    // the caller to process another read-only poll in this frame.
    public bool Process(Func<ReadOnlyMemory<byte>, (object Reply, bool Poll)> respond)
    {
        Flush();
        // Allow a reconnect alongside each of the six normal requests.
        while (waiting.Count + pending.Count < 12 && listener.Pending())
        {
            Socket socket;
            try { socket = listener.AcceptSocket(); }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionAborted or SocketError.ConnectionReset)
            {
                break;
            }
            try
            {
                socket.Blocking = false;
                waiting.Enqueue(new(socket));
            }
            catch (SocketException) { socket.Dispose(); }
        }

        for (var left = waiting.Count; left > 0; left--)
        {
            var request = waiting.Dequeue();
            var socket = request.Socket;
            var data = request.Data;
            var keep = false;
            try
            {
                if (Environment.TickCount64 >= request.Deadline) continue;
                if (!socket.Poll(0, SelectMode.SelectRead))
                {
                    waiting.Enqueue(request);
                    keep = true;
                    continue;
                }
                var remaining = SteamFrames.MaxRequest - data.WrittenCount;
                var size = Math.Clamp(socket.Available, 1, remaining);
                var buffer = data.GetSpan(size)[..size];
                var count = socket.Receive(buffer, SocketFlags.None);
                if (count == 0) continue;
                var end = buffer[..count].IndexOf((byte)'\n');
                if (end < 0 && count < remaining)
                {
                    data.Advance(count);
                    waiting.Enqueue(request);
                    keep = true;
                    continue;
                }

                // No delimiter within the limit is an invalid (empty) request.
                if (end >= 0) data.Advance(end);
                var (reply, poll) = respond(end < 0 ? default : data.WrittenMemory);
                var bytes = writer.Encode(reply);
                var sent = Send(socket, bytes);
                if (sent < bytes.Length)
                {
                    pending.Enqueue((socket, bytes[sent..].ToArray(), Environment.TickCount64 + 5000));
                    keep = true;
                }
                return poll;
            }
            catch (SocketException) { return false; } // This peer left. Never retry its move.
            finally { if (!keep) socket.Dispose(); }
        }
        return false;
    }

    private static int Send(Socket socket, ReadOnlySpan<byte> bytes)
    {
        var count = socket.Send(bytes, SocketFlags.None, out var error);
        if (error == SocketError.WouldBlock) return 0;
        if (error != SocketError.Success) throw new SocketException((int)error);
        return count;
    }

    private void Flush()
    {
        for (var left = pending.Count; left > 0; left--)
        {
            var (socket, tail, deadline) = pending.Dequeue();
            try
            {
                if (Environment.TickCount64 < deadline)
                {
                    var sent = Send(socket, tail.Span);
                    if (sent < tail.Length)
                    {
                        pending.Enqueue((socket, tail[sent..], deadline));
                        continue;
                    }
                }
            }
            catch (SocketException) { } // Already committed. The peer can rejoin.
            socket.Dispose();
        }
    }

    public void Dispose()
    {
        while (waiting.TryDequeue(out var request)) request.Socket.Dispose();
        while (pending.TryDequeue(out var reply)) reply.Socket.Dispose();
    }
}
