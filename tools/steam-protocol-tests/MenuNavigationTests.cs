using RootEngineProbe;

internal static class MenuNavigationTests
{
    public static void Run()
    {
        var buttons = new List<MenuButton>();
        for (var seat = 1; seat <= 6; seat++)
        {
            buttons.Add(new($"Inspect {seat}", 522, 713 - seat * 73, 67));
            if (seat != 3) buttons.Add(new($"Talk {seat}", 1072, 714 - seat * 73, 59));
        }
        var focus = 0;
        for (var seat = 1; seat <= 6; seat++)
        {
            if (buttons[focus].Name != $"Inspect {seat}") throw new Exception($"Missed table row {seat}");
            var right = MenuNavigation.Move(buttons, focus, MenuInput.Right);
            if (buttons[right].Name != (seat == 3 ? "Inspect 3" : $"Talk {seat}"))
                throw new Exception("Horizontal focus moved to the wrong seat");
            focus = MenuNavigation.Move(buttons, focus, MenuInput.Down);
        }
        if (buttons[focus].Name != "Inspect 6") throw new Exception("Focus escaped the final row");
        buttons.Insert(0, new("Copy diagnostics", 260, 90, 55));
        if (MenuNavigation.Initial(buttons, null) != 1) throw new Exception("The table must start at seat one");
        var confirm = new[] { new MenuButton("Confirm", 700, 20, 60), new MenuButton("Cancel", 200, 20, 60) };
        if (MenuNavigation.Initial(confirm, "disappeared") != 1)
            throw new Exception("Missing selection should return to a safe default");
        if (MenuNavigation.Initial(confirm, null) != 1 || !MenuNavigation.IsBack("Cancel") ||
            new[] { "Confirm", "Resign", "Quit game", "Send invitation", "Return to menu" }.Any(MenuNavigation.IsBack))
            throw new Exception("Back or initial focus can confirm a destructive choice");
        var pins = new[] { new MenuButton("Unlock 1", 200, 60, 40), new MenuButton("Unlock 6", 200, 10, 40) };
        if (MenuNavigation.Initial(pins, "Keep 6") != 1) throw new Exception("Pinning changed the focused seat");
    }
}
