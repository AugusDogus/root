using TMPro;
using tuber.client.match.ui;
using static RootEngineProbe.NativeMenuView;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

// Match controls stay separate from setup and the game's own board controls.
internal sealed class NativeMatchMenu
{
    private readonly NativeMenu menu;
    private readonly PrivateClient client;
    private readonly HostTable? host;
    private readonly NativeTableTalk talk;
    private SeatStatus[] Roster() => host?.Roster() ?? client.Lobby;
    private readonly Action returnHome;
    private float refreshAt;
    private bool resultsShown;
    private bool transitioning;
    private SeatStatus[] displayedSeats = Array.Empty<SeatStatus>();
    private TablePlayer[] displayedPlayers = Array.Empty<TablePlayer>();

    public NativeMatchMenu(NativeMenu menu, PrivateClient client, HostTable? host, NativeChat chat, Action returnHome)
    {
        this.menu = menu; this.client = client; this.host = host; this.returnHome = returnHome;
        talk = new(menu, client, chat, Show);
        client.ConfirmResignation = ConfirmResign;
    }

    public void Update(float now)
    {
        if (menu.Screen == "error") return;
        if (client.ConnectionInterrupted)
        {
            transitioning = false;
            return;
        }
        if (client.Transitioning)
        {
            if (!transitioning) menu.Connecting("Updating the table…", "Waiting for Root to finish the change and save the match.", returnHome);
            transitioning = true;
            return;
        }
        if (transitioning) { transitioning = false; menu.ReturnToBoard(); }
        if (client.Notice is { } notice)
        {
            client.Notice = null;
            menu.Notice("Action needs attention", notice);
        }
        if (client.GameOver && client.Standings.Length == 6 && menu.IsPlaying && !resultsShown) { resultsShown = true; Results(); }
        // Keep the pressed button alive through release and Unity's click event.
        // Connection state can change while the player is pressing a control.
        if (menu.Screen == "match" && UnityEngine.Input.anyKey)
            refreshAt = Math.Max(refreshAt, now + 0.3f);
        if (menu.Screen == "match" && now >= refreshAt)
        {
            refreshAt = now + 2;
            if (!Roster().SequenceEqual(displayedSeats) || !client.Players.SequenceEqual(displayedPlayers)) Show();
        }
    }

    public void Show()
    {
        menu.Dialog("match", client.Watching ? "Watching the table" : "Your table", 1180, 20, 780, "S_icon_PlayerIcon");
        menu.DiagnosticsButton(106, 590);
        displayedSeats = Roster();
        displayedPlayers = client.Players;
        var multiplayer = displayedSeats.Any(seat => seat.Seat != client.Seat && client.Setup.IsHumanSeat(seat.Seat - 1));
        foreach (var seat in displayedSeats)
        {
            var number = seat.Seat;
            var player = displayedPlayers[number - 1];
            var y = 127 + (number - 1) * 73;
            var view = menu.View;
            var invite = host is not null && HostTable.CanInvite(seat);
            var width = invite || multiplayer ? 854 : 1090;
            view.ActionArea($"Inspect {number}", 95, y, width, 67, () => Inspect(player));
            view.Faction(player.Faction, 115, y + 7, 53);
            view.Text(player.FactionName, 190, y, 295, 67, 24, TextAlignmentOptions.Left, Face.Bold);
            var owner = number == client.Seat ? "You" : client.Setup.IsHumanSeat(number - 1)
                ? MatchLobby.DisplayName(player.Name, number) : "";
            if (owner.Length > 0)
            {
                FitName(view.Text(owner, 496, y + 10, 238, 30, 21, TextAlignmentOptions.Left, Face.Bold), owner);
                view.Text(seat.State == "Resigned" ? "AI took over" : seat.State, 496, y + 35, 238, 25, 18, TextAlignmentOptions.Left);
            }
            else view.Text(seat.State, 496, y, 238, 67, 22, TextAlignmentOptions.Left);
            view.Text(player.Progress, 741, y, 126, 67, 23, face: Face.Bold);
            view.Icon("S_btn_LogEntryMagnify", width + 26, y + 14, 39);
            if (invite)
                view.Button(seat.State == "Waiting" ? "Invite" : "Manage", 962, y + 4, 220, 59,
                    () => menu.InviteSeat(number), id: $"Invite {number}");
            else if (multiplayer)
                view.Button(number == client.Seat ? "Table talk" : "Banter", 962, y + 4, 220, 59,
                    () => talk.Open(number), Style.Quiet, id: $"Talk {number}");
            else view.Text("Faction sheet", 909, y, 191, 67, 22, TextAlignmentOptions.Right, Face.Bold);
        }
        if (!client.GameOver && !client.Watching)
        {
            menu.View.Button("Resign", 494, 590, 286, 55, ConfirmResign);
        }
        if (client.GameOver) menu.View.Button("Results", 494, 590, 286, 55, Results);
        menu.View.Button("Return to menu", 803, 590, 350, 55, () => Confirm("Return to the menu?", host is null ? "Leave table" : "Stop hosting",
            host is null ? "You will leave this table. The host can invite you again."
                : "This stops the match for everyone. Saved moves are kept, but any active turn timer keeps running. Resume later and send new invitations.", returnHome));
        menu.View.Button("Steam friends", 246, 700, 380, 55, () => menu.OpenFriends(Show), Style.Quiet);
        menu.View.Button("Back to game", 654, 700, 380, 55, menu.ReturnToBoard, Style.Primary);
    }

    private void Inspect(TablePlayer player)
    {
        // A prompt index follows the local board order, which is different
        // for each guest. Resolve the active native button at click time.
        var target = Object.FindObjectsOfType<PlayerInformationButton>()
            .FirstOrDefault(button => button.parent?.data?.OwningPlayerID?.ToString() == player.Account);
        if (target == null)
        {
            menu.Notice("Faction sheet unavailable", "Root is still setting up this player. Return to the board and try again after the next action.");
            return;
        }
        menu.ReturnToBoard();
        target.Event_ShowInformation();
    }

    private void ConfirmResign()
    {
        if (client.Watching) { Show(); return; }
        if (client.ConnectionInterrupted)
        {
            menu.Error("The host is disconnected. A resignation cannot be confirmed until the host resumes the match.", returnHome: returnHome);
            return;
        }
        Confirm("Resign from this match?", "Resign",
            "Root's AI will take over your faction permanently.\nYou can stay to watch and chat.", client.Resign);
    }

    private void Confirm(string title, string actionLabel, string detail, Action action)
    {
        menu.Dialog("confirm", title, 940, 197, 603, "S_icon_Info");
        menu.View.Text(detail, 240, 305, 800, 137, 27);
        menu.View.Button("Cancel", 254, 475, 360, 70, Show);
        menu.View.Button(actionLabel, 666, 475, 360, 70, () => { menu.ReturnToBoard(); action(); }, Style.Danger, id: "Confirm");
    }

    private void Results()
    {
        var winners = client.Standings.Where(standing => standing.Won).ToArray();
        var heading = winners.Length switch
        {
            0 => "Match complete",
            1 => $"{MatchSetup.FactionName(winners[0].Faction)} wins!",
            _ when winners.Any(player => player.Result is MatchStanding.Finish.Coalition) => "Coalition victory!",
            _ => "Shared victory!"
        };
        menu.Dialog("results", heading, 1100, 30, 770, "S_icon_CrownHeader");
        var view = menu.View;
        for (var index = 0; index < client.Standings.Length; index++)
        {
            var standing = client.Standings[index];
            var y = 149 + index * 76;
            var tint = standing.Won ? new UnityEngine.Color(1, .73f, .34f) : new UnityEngine.Color(1, .93f, .79f);
            view.Art("S_btn_9sliceBackerOffWhite", 143, y, 994, 72, tint);
            view.Faction(standing.Faction, 165, y + 7, 58);
            view.Text(MatchSetup.FactionName(standing.Faction), 245, y, 320, 72, 26, TextAlignmentOptions.Left, Face.Bold);
            if (standing.Won)
            {
                view.Icon("S_icon_CrownHeader", 577, y + 13, 46);
                view.Text("Winner", 627, y, 102, 72, 23, TextAlignmentOptions.Left, Face.Bold);
            }
            view.Text(standing.Detail, 741, y, 363, 72, 25, TextAlignmentOptions.Right, Face.Bold);
        }
        view.Button("View final board", 150, 650, 450, 70, menu.ReturnToBoard);
        view.Button("Return to menu", 680, 650, 450, 70, returnHome, Style.Primary);
    }
}
