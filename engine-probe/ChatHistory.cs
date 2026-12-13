namespace RootEngineProbe;

// Filtering is local to one table. Keep the acknowledged messages so that an
// unmute can reveal them immediately, without another request or notification.
internal sealed class ChatHistory
{
    private readonly HashSet<string> muted = new(StringComparer.OrdinalIgnoreCase);
    private ChatEntry[] all = Array.Empty<ChatEntry>();
    public ChatEntry[] Visible { get; private set; } = Array.Empty<ChatEntry>();
    public long LatestId => all.Length == 0 ? 0 : all[^1].Id;
    public bool IsMuted(string account) => muted.Contains(account);

    public bool Apply(ChatEntry[] messages)
    {
        if (all.AsSpan().SequenceEqual(messages)) return false;
        all = messages.ToArray();
        return Filter();
    }

    public bool SetMuted(string account, bool mute)
    {
        if (mute ? !muted.Add(account) : !muted.Remove(account)) return false;
        return Filter();
    }

    private bool Filter()
    {
        var visible = muted.Count == 0 ? all : all.Where(message => !IsMuted(message.Account)).ToArray();
        if (visible.AsSpan().SequenceEqual(Visible)) return false;
        Visible = visible;
        return true;
    }

    // The server drops old messages when the 128-message window fills. Reuse
    // native messages only when the full record (not just its ID) still agrees.
    public static int Retained(ChatEntry[] prior, ChatEntry[] next)
    {
        if (prior.Length == 0 || next.Length == 0) return 0;
        var start = 0;
        while (start < prior.Length && prior[start].Id < next[0].Id) start++;
        var count = prior.Length - start;
        return count <= next.Length && prior.AsSpan(start).SequenceEqual(next.AsSpan(0, count)) ? count : 0;
    }
}
