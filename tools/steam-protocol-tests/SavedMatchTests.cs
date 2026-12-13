using System.Text.Json;
using RootEngineProbe;

internal static class SavedMatchTests
{
    public static void Run()
    {
        var data = Path.Combine(Path.GetTempPath(), "root-saves-" + Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(Path.Combine(data, "saves"));
        string Write(string name, int days, bool finished = false, string build = "22238765")
        {
            var path = Path.Combine(folder.FullName, name);
            var results = new string?[6];
            if (finished) results[0] = "private result";
            var checkpoint = new
            {
                Version = 4, Build = build, CompletionMessages = results, Chat = new[] { "private chat" },
                Initialization = new { ChosenMap = "Lake", ChosenDeck = "ExilesAndPartisans", saveData = new { turnNumber = 9 } }
            };
            File.WriteAllText(path, JsonSerializer.Serialize(checkpoint));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days));
            return path;
        }
        try
        {
            if (SavedMatch.List(data).Length != 0) throw new Exception("Empty match list contains entries");
            Write("z-old.json", 4, finished: true);
            var recent = Write("a-recent.json", 1);
            Write("another.json.tmp", 0);
            var names = SavedMatch.List(data);
            if (!names.SequenceEqual(new[] { "a-recent.json", "z-old.json" }))
                throw new Exception("Save list must sort by last play and exclude temporary files");
            var preview = SavedMatch.Read(data, names[0]);
            if (preview.Description != "Lake · Exiles & Partisans · Turn 9" || preview.Problem is not null)
                throw new Exception("Preview omits match details or exposes private information");
            if (!SavedMatch.Read(data, names[1]).Description.EndsWith("Complete", StringComparison.Ordinal))
                throw new Exception("Completed game missing its result marker");
            var original = File.ReadAllBytes(recent);
            Write("different.json", 1, build: "other");
            File.WriteAllText(Path.Combine(folder.FullName, "corrupt.json"), "{");
            foreach (var name in new[] { "missing.json", "different.json", "corrupt.json", "../a-recent.json" })
                if (SavedMatch.Read(data, name).Problem is null)
                    throw new Exception("An unreadable save was presented as a playable match");
            if (!File.ReadAllBytes(recent).SequenceEqual(original))
                throw new Exception("Reading a preview modified a match");
        }
        finally { Directory.Delete(data, true); }
    }
}
