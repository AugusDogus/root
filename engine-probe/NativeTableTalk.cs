using TMPro;
using static RootEngineProbe.NativeMenuView;

namespace RootEngineProbe;

// These are ordinary authenticated public chat messages. Preview the exact
// line, including the addressed faction, before anything leaves this client.
internal sealed class NativeTableTalk
{
    private readonly NativeMenu menu;
    private readonly PrivateClient client;
    private readonly NativeChat chat;
    private readonly Action back;

    public NativeTableTalk(NativeMenu menu, PrivateClient client, NativeChat chat, Action back)
    {
        this.menu = menu;
        this.client = client;
        this.chat = chat;
        this.back = back;
    }

    public void Open(int seat)
    {
        var target = client.Players[seat - 1];
        var self = seat == client.Seat;
        var addressed = self ? "" : target.Faction == 4 ? $"Seat {seat}, " : target.FactionName + ", ";
        var lines = self
            ? new[] { "Well played!", "Who's keeping an eye on the leader?", "One minute, please.", "Good game, everyone!" }
            : new[] { "well played!", "a truce until my next turn?", "save a clearing for the rest of us.", Quip(target.Faction) };
        menu.Dialog("talk", self ? "Table talk" : target.FactionName, 1010, 59, 741, "S_icon_ChatExpand");
        var view = menu.View;
        var mute = !self && client.Setup.IsHumanSeat(seat - 1);
        if (mute) view.Text(MatchLobby.DisplayName(target.Name, seat), 184, 155, 912, 42, 24, face: Face.Bold);
        view.Text("Choose a message to send to everyone at the table.", 185, mute ? 194 : 170, 910, 36, 23);
        for (var i = 0; i < lines.Length; i++)
        {
            var text = addressed + lines[i];
            var y = 235 + i * 82;
            view.ActionArea($"Send line {i + 1}", 181, y, 918, 72, () =>
            {
                var current = client.Players[seat - 1];
                if (!self && (current.Faction != target.Faction || current.Account != target.Account))
                {
                    Open(seat);
                    return;
                }
                client.SendChat(text);
                menu.ReturnToBoard();
                chat.OpenBoard();
            });
            view.Text(text, 208, y, 866, 72, 25, TextAlignmentOptions.Left);
        }
        if (mute)
        {
            var muted = chat.IsMuted(target.Account);
            view.Text(muted ? "Messages from this player are hidden for you." : "Mute hides this player's messages only for you.",
                195, 568, 890, 40, 21);
            view.Button(muted ? "Unmute player" : "Mute player", 651, 632, 411, 63, () =>
            {
                chat.SetMuted(target.Account, !muted);
                Open(seat);
            }, Style.Quiet);
        }
        view.Button("Back to table", mute ? 217 : 439, 632, 402, 63, back);
    }

    private static string Quip(int faction) => faction switch
    {
        0 => "all those sawmills and still no plan?",
        1 => "your decree has a typo.",
        2 => "my sympathy is wearing thin.",
        3 or 5 => "those boots have seen enough of my clearings.",
        6 => "I liked you better before you found religion.",
        7 => "at those prices, I'll swim.",
        8 => "dig a little deeper. You might find a strategy.",
        9 => "that plot twist was visible from the next forest.",
        14 => "that's a lot of noise for one little rat.",
        15 => "are you collecting relics or just dust?",
        _ => "even the rabbits saw that coming."
    };
}
