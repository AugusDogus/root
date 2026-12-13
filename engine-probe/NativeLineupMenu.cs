using TMPro;
using tuber.client.menus.prompts;
using static RootEngineProbe.NativeMenuView;

namespace RootEngineProbe;

internal sealed class NativeLineupMenu
{
    private readonly NativeMenu menu;
    private NativeMenuView View => menu.View;

    public NativeLineupMenu(NativeMenu menu) => this.menu = menu;

    public void Open(ConfigureGamePrompt prompt)
    {
        if (NativeLineup.Restriction(prompt) is { } restriction) { Explain(restriction); return; }
        try { Show(new NativeLineup(prompt)); }
        catch (InvalidDataException error) { Explain(error.Message); }
    }

    private void Explain(string text)
    {
        menu.Dialog("lineup-help", "Choose a lineup", 850, 179, 621, "S_icon_RandomFactions");
        View.Text(text, 302, 293, 676, 155, 27);
        View.Button("Back to setup", 427, 507, 426, 66, menu.SetupToolbar);
    }

    private void Show(NativeLineup lineup)
    {
        menu.Dialog("lineup", "Choose a lineup", 1090, 20, 780, "S_icon_RandomFactions");
        View.Text("Keep a faction or shuffle it. Friends choose in the lobby.", 146, 122, 988, 44, 25);
        for (var seat = 0; seat < 6; seat++) Row(lineup, seat);
        var guests = lineup.Guests;
        if (guests > 0)
            View.Button("Fill open seats with AI", 145, 581, 397, 54, () => { lineup.Fill(); Show(lineup); });
        var status = lineup.Preview switch
        {
            null => "No compatible lineup. Unlock a faction or allow more in Game Settings.",
            { Reach: { } reach } => $"Reach {reach}  ·  Recommended minimum {lineup.Minimum}",
            _ when guests > 0 => guests == 1 ? "1 seat open for a friend" : $"{guests} seats open for friends",
            _ => "Clockwork keeps its current configuration."
        };
        View.Text(status, guests > 0 ? 561 : 160, 573, guests > 0 ? 574 : 960, 68, 24, face: Face.Bold);
        View.Button("Cancel", 145, 665, 264, 68, menu.SetupToolbar);
        if (lineup.CanShuffle)
            View.Button("Shuffle", 447, 665, 312, 68, () => { lineup.Shuffle(); Show(lineup); }, icon: "S_icon_RandomFactions");
        if (lineup.Preview is not null)
            View.Button("Use lineup", 795, 665, 340, 68, () =>
            {
                if (lineup.Apply()) menu.SetupToolbar();
                else Explain("The setup changed. Close this preview and review the current seats before trying again.");
            }, Style.Primary);
    }

    private void Row(NativeLineup lineup, int index)
    {
        var faction = lineup.Faction(index);
        var guest = lineup.Open(index);
        var fixedBot = MatchSetup.IsClockwork(faction);
        var pinned = lineup.Pinned(index);
        var top = 177 + index * 65;
        View.Art("S_btn_9sliceBackerOffWhite", 140, top, 1000, 61,
            new UnityEngine.Color(.98f, .89f, .72f, .94f));
        View.Text((index + 1).ToString(), 155, top, 50, 60, 26, face: Face.Bold);
        View.Faction(faction, 208, top + 6, 49);
        var name = guest ? "Friend chooses" : faction == 4 ? "Unassigned" : MatchSetup.FactionName(faction);
        View.Text(name, 278, top, 375, 60, 26, TextAlignmentOptions.Left, Face.Bold).name = "Lineup faction";
        if (fixedBot)
        {
            View.Text("Clockwork", 735, top, 300, 60, 24);
            return;
        }
        if (index == 0) View.Text("You", 643, top, 244, 60, 25);
        else
            View.Button(guest ? "Use AI" : "Open seat", 673, top + 7, 212, 47,
                () => { lineup.SwitchSeat(index); Show(lineup); }, Style.Quiet, id: $"Switch {index + 1}");
        if (!guest && (pinned || lineup.Preview is not null))
            View.Button(pinned ? "Unlock" : "Keep", 899, top + 7, 219, 47,
                () => { lineup.TogglePin(index); Show(lineup); }, pinned ? Style.Primary : Style.Secondary,
                icon: pinned ? "S_icon_Lock" : null, id: (pinned ? "Unlock " : "Keep ") + (index + 1));
    }
}
