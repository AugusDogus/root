using System.Text.Json;
using RootEngineProbe;

internal static class ChatTests
{
    public static void Run()
    {
        long now = 0;
        var chat = new MatchChat(() => now);
        var account = Guid.NewGuid().ToString();
        JsonElement Request(string text) => JsonSerializer.SerializeToElement(new { text, seat = 5, name = "spoofed" });
        void Check(bool condition, string detail) { if (!condition) throw new Exception(detail); }
        Check(chat.Add(0, account, "Host", Request("hello")) == ChatResult.Accepted, "First chat rejected");
        Check(chat.Messages[0] is { Seat: 1, Name: "Host", Text: "hello" } && chat.Messages[0].Account == account, "Chat identity must come from authority");
        Check(chat.Add(0, account, "Host", Request("too soon")) == ChatResult.ChatRateLimited, "Flood accepted");
        Check(chat.Add(1, account, "Friend", Request("hi")) == ChatResult.Accepted, "Different seat throttled");
        foreach (var text in new[] { "", "  ", "line\nfeed", new string('a', 501) })
            Check(chat.Add(1, account, "Friend", Request(text)) == ChatResult.InvalidChat, "Invalid text accepted");
        for (var i = 0; i < 140; i++) { now += 1000; Check(chat.Add(0, account, "Host", Request($"Message {i}")) == ChatResult.Accepted, "Valid message rejected"); }
        Check(chat.Messages.Length == MatchChat.Capacity && chat.Messages[0].Id == 15, "Chat history must stay bounded");
        Check(chat.Read(JsonSerializer.SerializeToElement(new { chatVersion = chat.Version })) is null, "Unchanged history resent");
        var update = chat.Read(JsonSerializer.SerializeToElement(new { chatVersion = 0 }));
        Check(update is not null && update.Messages.Length == MatchChat.Capacity, "Reconnect lacks history");
        var restored = new MatchChat();
        restored.Restore(MatchChat.Parse(JsonSerializer.SerializeToElement(update)).Messages);
        Check(restored.Version == chat.Version && restored.Messages.SequenceEqual(chat.Messages), "Chat save round trip failed");
        try { restored.Restore(new[] { chat.Messages[1], chat.Messages[0] }); throw new Exception("Unordered chat accepted"); }
        catch (InvalidDataException) { Check(restored.Version == chat.Version, "Invalid restore discarded history"); }

        var timeline = new ChatHistory();
        var prior = restored.Messages;
        Check(timeline.Apply(prior) && !timeline.Apply(prior), "Unchanged chat should not rebuild");
        var guest = Guid.NewGuid().ToString();
        var incoming = new ChatEntry(prior[^1].Id + 1, 2, guest, "Host", "Last message", 10);
        var next = prior.Skip(1).Append(incoming).ToArray();
        Check(ChatHistory.Retained(prior, next) == 127, "Capacity rollover should keep 127 native messages");
        Check(ChatHistory.Retained(prior, prior.Append(incoming).ToArray()) == 128, "Append rebuilt previous messages");
        var altered = next.ToArray();
        altered[1] = altered[1] with { Text = "Another message" };
        Check(ChatHistory.Retained(prior, altered) == 0, "A matching message ID hid changed text");
        Check(timeline.Apply(next) && timeline.SetMuted(guest, true), "Guest could not be muted");
        Check(timeline.Visible.SequenceEqual(prior.Skip(1)) && timeline.LatestId == incoming.Id,
            "Mute must match the actual sender even if another player uses their name");
        Check(timeline.SetMuted(guest, false) && timeline.Visible.SequenceEqual(next), "Unmute lost earlier history");
        Check(!timeline.SetMuted(guest, false) && timeline.Visible.SequenceEqual(next), "Unmuting again changed history");
        Check(timeline.Apply(Array.Empty<ChatEntry>()) && timeline.Visible.Length == 0 && timeline.LatestId == 0,
            "An empty host history did not clear the display");
    }
}
