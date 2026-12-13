namespace RootEngineProbe;

// Match controls stay separate from setup and the game's own board controls.
internal sealed class NativeMatchMenu
{
    private readonly NativeMenu menu;
    private readonly PrivateClient client;
    private readonly HostTable? host;
    private SeatStatus[] Roster() => host?.Roster() ?? client.Lobby;
    private readonly Action returnHome;
    private float refreshAt;
    private bool resultsShown;
    private bool transitioning;
    private SeatStatus[] displayedSeats = Array.Empty<SeatStatus>();

    public NativeMatchMenu(NativeMenu menu, PrivateClient client, HostTable? host, Action returnHome)
    {
        this.menu = menu; this.client = client; this.host = host; this.returnHome = returnHome;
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
            if (!Roster().SequenceEqual(displayedSeats)) Show();
        }
    }

    public void Show()
    {
        menu.Dialog("match", "Your table", 1180, 20, 780, "S_icon_PlayerIcon");
        menu.DiagnosticsButton(106, 590);
        displayedSeats = Roster();
        foreach (var seat in displayedSeats)
        {
            var y = 123 + (seat.Seat - 1) * 71;
            menu.View.Text($"{seat.Seat}. {seat.Name}", 80, y, 550, 55, 23);
            menu.View.Text(seat.State, 640, y, 290, 55, 21);
            if (host is not null && HostTable.CanInvite(seat))
                menu.View.Button(seat.State == "Waiting" ? "Invite" : "Manage", 955, y, 245, 50,
                    () => menu.InviteSeat(seat.Seat), id: $"Invite {seat.Seat}");
        }
        var self = client.Lobby.FirstOrDefault(seat => seat.Seat == client.Seat);
        if (!client.GameOver && self?.State != "Resigned")
        {
            menu.View.Button("Resign", 494, 590, 286, 55, ConfirmResign);
        }
        if (client.GameOver) menu.View.Button("Results", 494, 590, 286, 55, Results);
        menu.View.Button("Return to menu", 803, 590, 350, 55, () => Confirm("Return to the menu?",
            host is null ? "You will leave this table. The host can invite you again."
                : "This stops the match for everyone. Saved moves are kept, but any active turn timer keeps running. Resume later and send new invitations.", returnHome));
        menu.View.Button("Back to game", 450, 700, 380, 55, menu.ReturnToBoard);
    }

    private void ConfirmResign()
    {
        if (client.ConnectionInterrupted)
        {
            menu.Error("The host is disconnected. A resignation cannot be confirmed until the host resumes the match.", returnHome: returnHome);
            return;
        }
        Confirm("Resign from this match?",
            "Root's AI will take over your faction. This cannot be undone. You can stay to watch the match.", client.Resign);
    }

    private void Confirm(string title, string detail, Action action)
    {
        menu.Dialog("confirm", title, 970, 145, 655, "S_icon_Info");
        menu.View.Text(detail, 240, 260, 800, 150, 24);
        menu.View.Button("Cancel", 250, 525, 340, 65, Show);
        menu.View.Button("Confirm", 690, 525, 340, 65, () => { menu.ReturnToBoard(); action(); });
    }

    private void Results()
    {
        menu.Dialog("results", "Match complete", 1100, 40, 760, "S_icon_CrownHeader");
        var winners = client.Standings.Where(standing => standing.Won).ToArray();
        menu.View.Text(winners.Length > 1 ? $"{winners.Length} factions won together."
            : winners.Length == 1 ? $"Winner: {winners[0].Faction}" : "The match has ended.", 230, 140, 820, 60, 30);
        for (var index = 0; index < client.Standings.Length; index++)
        {
            var standing = client.Standings[index];
            menu.View.Text(standing.Faction, 150, 230 + index * 50, 600, 45, 24);
            menu.View.Text(standing.Dominance ? "Dominance victory" : $"{standing.Score} points" + (standing.Won ? " · Winner" : ""), 760, 230 + index * 50, 380, 45, 23);
        }
        menu.View.Button("View final board", 150, 650, 450, 65, menu.ReturnToBoard);
        menu.View.Button("Return to menu", 680, 650, 450, 65, returnHome);
    }
}
