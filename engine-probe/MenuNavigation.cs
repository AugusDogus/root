namespace RootEngineProbe;

internal enum MenuInput { Up, Down, Left, Right, Accept, Back, Toolbar }
internal readonly record struct MenuButton(string Name, float X, float Y, float Height);

// Only reachable buttons from one menu page enter the navigation graph.
internal static class MenuNavigation
{
    public static bool IsBack(string name) => name is "Back" or "Cancel" or "Back to table" or "Back to menu"
        or "Back to game" or "Back to lobby" or "Back to setup" or "View final board";

    public static int Initial(IReadOnlyList<MenuButton> buttons, string? previous)
    {
        var fallback = 0;
        for (var i = 0; i < buttons.Count; i++)
        {
            var name = buttons[i].Name;
            if (name == previous) return i;
            if (name is "Cancel" or "Back to table" or "Inspect 1") fallback = i;
            // Pinning a lineup row rebuilds that row under a new label.
            if (previous is not null && (name.StartsWith("Keep ") && previous == "Unlock " + name[5..] ||
                name.StartsWith("Unlock ") && previous == "Keep " + name[7..])) return i;
        }
        return fallback;
    }

    public static int Move(IReadOnlyList<MenuButton> buttons, int selected, MenuInput direction)
    {
        var origin = buttons[selected];
        var best = selected;
        var nearest = float.PositiveInfinity;
        for (var i = 0; i < buttons.Count; i++)
        {
            var candidate = buttons[i];
            var dx = candidate.X - origin.X;
            var dy = candidate.Y - origin.Y;
            var sameRow = Math.Abs(dy) < Math.Min(origin.Height, candidate.Height) / 2;
            // Prefer the closest row, then the nearest column in that row.
            // Coordinates use Unity's bottom-left screen origin.
            var distance = direction switch
            {
                MenuInput.Left when sameRow && dx < 0 => -dx,
                MenuInput.Right when sameRow && dx > 0 => dx,
                MenuInput.Up when !sameRow && dy > 0 => dy + Math.Abs(dx) * .04f,
                MenuInput.Down when !sameRow && dy < 0 => -dy + Math.Abs(dx) * .04f,
                _ => float.PositiveInfinity
            };
            if (distance >= nearest) continue;
            nearest = distance;
            best = i;
        }
        return best;
    }
}
