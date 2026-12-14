using TMPro;
using static RootEngineProbe.NativeMenuView;

namespace RootEngineProbe;

internal sealed class NativeInvitationMenu
{
    private const int PageSize = 5;
    private readonly NativeMenu menu;
    private readonly HostTable table;
    private readonly PrivateClient client;
    private NativeMenuView View => menu.View;
    private string ReturnLabel => menu.IsPlaying ? "Back to game" : "Back to lobby";

    public NativeInvitationMenu(NativeMenu menu, HostTable table, PrivateClient client)
    {
        this.menu = menu;
        this.table = table;
        this.client = client;
    }

    public bool Available => table.AnyAvailable;

    private string Title(int seat)
    {
        var faction = client.Setup.Factions[seat - 1];
        return faction == 4 ? $"Seat {seat}" : $"Seat {seat} · {MatchSetup.FactionName(faction)}";
    }

    public void Seats()
    {
        var seats = table.Roster().Where(HostTable.CanInvite).ToArray();
        var inset = (5 - Math.Max(1, seats.Length)) * 36;
        menu.Dialog("seats", "Invite Steam friends", 840, 66 + inset, 734 - inset, "S_icon_FriendInvSent");
        var description = seats.Length == 0 ? "All human seats are occupied." :
            "Choose an open seat or manage a previous invitation.";
        View.Text(description, 271, 166 + inset, 738, 50, 24);
        for (var index = 0; index < seats.Length; index++)
        {
            var seat = seats[index];
            var top = 237 + inset + index * 73;
            View.ActionArea($"Seat {seat.Seat}", 271, top, 738, 64, () => Choose(seat.Seat));
            View.Text(Title(seat.Seat), 300, top, 457, 64, 25, TextAlignmentOptions.Left, Face.Bold);
            View.Text(seat.State == "Waiting" ? "Open" : seat.State, 770, top, 209, 64, 23, TextAlignmentOptions.Right);
        }
        View.Button(ReturnLabel, 455, 624 - inset, 370, 64, menu.ReturnToBoard);
    }

    public void Choose(int number)
    {
        var seat = table.Roster().FirstOrDefault(candidate => candidate.Seat == number);
        if (seat is null || !HostTable.CanInvite(seat))
        {
            menu.Notice("Seat unavailable", "The player may have rejoined. Check the current table before inviting another friend.");
            return;
        }
        if (table.Owner(number) is not { } owner) { Friends(number, table.Friends(), 0); return; }
        menu.Dialog("invitation", Title(number), 850, 156, 648, "S_icon_FriendInvSent");
        View.Text(seat.State == "Invited" ? "Waiting for your friend to join" : "Player disconnected",
            270, 277, 740, 58, 30, face: Face.Bold);
        View.Text("Send another invitation to the same friend or choose a replacement.", 304, 345, 672, 90, 25);
        View.Button("Invite again", 280, 463, 340, 62, () => Send(number, owner), Style.Primary);
        View.Button("Reassign", 660, 463, 340, 62, () => ConfirmRelease(number));
        View.Button("Back", 490, 551, 300, 56, Seats);
    }

    private void ConfirmRelease(int seat)
    {
        menu.Dialog("confirm", "Reassign this seat?", 850, 178, 622, "S_icon_Info");
        View.Text(Title(seat), 293, 292, 694, 54, 28, face: Face.Bold);
        View.Text("The previous invitation will stop working. You can then invite a different friend.",
            315, 347, 650, 108, 25);
        View.Button("Cancel", 279, 494, 334, 66, () => Choose(seat));
        View.Button("Reassign", 667, 494, 334, 66, () =>
        {
            if (!table.Release(seat))
                menu.Notice("Seat still in use", "Wait for the player to disconnect and any pending move to finish, then try again.");
            else if (client.PendingLobby is null) Choose(seat);
            else
            {
                // Wait for the authority to forget the old name, faction and
                // join confirmation before another player can accept an invite.
                menu.Dialog("releasing", "Reassigning seat", 796, 255, 545, "S_icon_FriendInvSent");
                View.Text("Clearing the previous invitation…", 301, 366, 678, 100, 27);
            }
        }, Style.Danger, id: "Confirm");
    }

    private void Friends(int seat, SteamFriend[] people, int offset)
    {
        menu.Dialog("friends", Title(seat), 860, 47, 753, "S_icon_FriendInvSent");
        View.Text("Your friend needs to have Six Player open.", 270, 147, 740, 49, 24);
        if (people.Length == 0)
        {
            View.Text("No Steam friends found. Check your Steam connection and try again.", 292, 281, 696, 116, 26);
            View.Button("Try again", 478, 447, 324, 64, () => Friends(seat, table.Friends(), 0));
        }
        for (var index = offset; index < Math.Min(offset + PageSize, people.Length); index++)
        {
            var person = people[index];
            var y = 208 + (index - offset) * 68;
            View.ActionArea($"Friend {index + 1}", 300, y, 680, 62,
                () => ConfirmFriend(seat, person, () => Friends(seat, people, offset)));
            View.Icon("S_icon_PlayerIcon", 323, y + 12, 38);
            View.Text(person.Label, 380, y + 10, 572, 43, 27, TextAlignmentOptions.Left, Face.Bold);
        }
        if (people.Length > PageSize)
        {
            if (offset > 0) View.Button("Previous", 300, 565, 224, 56, () => Friends(seat, people, offset - PageSize));
            View.Text($"{offset / PageSize + 1} of {(people.Length + PageSize - 1) / PageSize}", 525, 565, 230, 56, 23);
            if (offset + PageSize < people.Length)
                View.Button("Next", 756, 565, 224, 56, () => Friends(seat, people, offset + PageSize));
        }
        View.Button("Back", 464, 650, 352, 61, Seats);
    }

    private void ConfirmFriend(int seat, SteamFriend person, Action cancel)
    {
        menu.Dialog("confirm-invite", "Send invitation?", 850, 178, 622, "S_icon_FriendInvSent");
        View.Text(person.Label, 286, 301, 708, 94, 30, face: Face.Bold);
        View.Text(Title(seat), 276, 401, 728, 52, 26);
        View.Button("Cancel", 279, 494, 334, 66, cancel);
        View.Button("Send invitation", 667, 494, 334, 66, () => Send(seat, person.Id), Style.Primary);
    }

    private void Send(int seat, ulong recipient)
    {
        var result = table.Invite(seat, recipient);
        var sent = result == InviteOutcome.Sent;
        menu.Dialog(sent ? "invitation-result" : "invitation-failed", sent ? "Steam invitation" : "Invitation not sent",
            820, 134, 666, "S_icon_FriendInvSent");
        View.Text(HostTable.Message(result), 290, 270, 700, 138, 27);
        View.Button("Manage seats", 445, 435, 390, 64, Seats);
        View.Button(ReturnLabel, 445, 543, 390, 64, menu.ReturnToBoard, Style.Primary);
    }
}
