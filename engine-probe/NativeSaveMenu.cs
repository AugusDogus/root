using TMPro;
using static RootEngineProbe.NativeMenuView;

namespace RootEngineProbe;

internal sealed class NativeSaveMenu
{
    private const int PageSize = 5;
    private readonly NativeMenu menu;
    private readonly string data;
    private readonly Action<string> resume;
    private Task<Page>? loading;
    private sealed record Page(string[] Names, int Offset, SavedMatch[] Matches);

    public NativeSaveMenu(NativeMenu menu, string data, Action<string> resume)
    {
        this.menu = menu;
        this.data = data;
        this.resume = resume;
    }

    public void Open() => Load(null, 0);

    private void Load(string[]? names, int offset)
    {
        menu.Dialog("loading-saves", "Resume a game", 800, 210, 590, "S_icon_Save");
        menu.View.Text("Reading your saved matches…", 310, 342, 660, 60, 27);
        menu.View.Button("Back", 480, 480, 320, 62, menu.Home);
        // Checkpoints can be large. Only read the visible page, off Unity's thread.
        loading = Task.Run(() =>
        {
            var list = names ?? SavedMatch.List(data);
            var matches = list.Skip(offset).Take(PageSize).Select(name => SavedMatch.Read(data, name)).ToArray();
            return new Page(list, offset, matches);
        });
    }

    public void Update()
    {
        if (loading is not { IsCompleted: true } task) return;
        loading = null;
        if (menu.Screen != "loading-saves") return;
        try { Show(task.GetAwaiter().GetResult()); }
        catch (Exception issue) when (issue is IOException or UnauthorizedAccessException)
        {
            menu.Notice("Cannot open saves", "Root could not read the saves folder. Check its permissions and try again. Your files are unchanged.");
        }
    }

    private void Show(Page page)
    {
        var view = menu.View;
        if (page.Matches.Length == 0)
        {
            menu.Dialog("saves", "Resume a game", 800, 190, 610, "S_icon_Save");
            view.Text("No saved games yet", 300, 307, 680, 52, 30, face: Face.Bold);
            view.Text("Host a match and it will be saved here after each move.", 340, 366, 600, 78, 25);
            view.Button("Back", 480, 493, 320, 65, menu.Home);
            return;
        }
        menu.Dialog("saves", "Resume a game", 944, 55, 745, "S_icon_Save");
        var count = page.Names.Length;
        view.Text("Last played", 226, 161, 280, 40, 22, TextAlignmentOptions.Left, Face.Bold);
        view.Text("Map, deck and progress", 536, 161, 396, 40, 22, TextAlignmentOptions.Left, Face.Bold);
        view.Text($"{page.Offset + 1} to {page.Offset + page.Matches.Length} of {count}", 936, 161, 124, 40, 21, TextAlignmentOptions.Right);
        for (var index = 0; index < page.Matches.Length; index++)
        {
            var save = page.Matches[index];
            var top = 207 + index * 78;
            var date = save.LastPlayed == default ? "Unknown date" : save.LastPlayed.ToString("MMM d, yyyy  h:mm tt");
            view.ActionArea($"Save {index + 1}", 204, top, 872, 68, () =>
            {
                if (save.Problem is null) resume(save.Name);
                else
                {
                    menu.Dialog("unavailable", "Cannot resume", 800, 190, 610, "S_icon_Save");
                    view.Text(save.Problem + "\nChoose another save. Your files are unchanged.", 305, 296, 670, 165, 25);
                    view.Button("Back", 480, 493, 320, 65, () => Show(page));
                }
            });
            view.Text(date, 226, top + 2, 298, 68, 23, TextAlignmentOptions.Left, Face.Bold);
            view.Text(save.Description, 536, top, 473, 68, 23, TextAlignmentOptions.Left);
            if (save.Problem is null) view.Text("›", 1014, top, 48, 68, 40, face: Face.Bold);
            else view.Icon("S_icon_Info", 1021, top + 17, 34);
        }
        view.Button("Back", 205, 634, 250, 64, menu.Home);
        if (page.Offset > 0) view.Button("Previous", 560, 634, 248, 64, () => Load(page.Names, page.Offset - PageSize));
        if (page.Offset + PageSize < count)
            view.Button("Next", 825, 634, 250, 64, () => Load(page.Names, page.Offset + PageSize), Style.Primary);
    }
}
