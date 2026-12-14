using System.Text.Json;
using System.Diagnostics;
using RootEngineProbe;

internal static class SavedMatchTests
{
    // Isolate the mod's envelope cost from Root's serializer and disk speed.
    // Read only a lab fixture and report timing and sizes, never its contents.
    public static void Profile(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > SavedMatch.MaximumBytes) throw new InvalidDataException("Fixture exceeds the checkpoint limit.");
        var sample = JsonSerializer.Deserialize<CheckpointDocument>(stream);
        if (sample is not { Version: 4, Timers: not null, Chat: not null }) throw new InvalidDataException("Expected a v4 checkpoint.");
        var native = sample.Initialization;
        void Measure(string name, Action write)
        {
            write();
            const int count = 15;
            var times = new double[count];
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < count; i++)
            {
                var start = Stopwatch.GetTimestamp();
                write();
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / count;
            Array.Sort(times);
            Console.WriteLine($"{name} length={stream.Length} samples={count} medianMs={times[count / 2]:F2} bytesPerSave={allocated}");
        }
        Measure("DOM", () =>
        {
            using var parsed = JsonDocument.Parse(native);
            JsonSerializer.Serialize(Stream.Null, new { sample.Version, sample.Build, Initialization = parsed.RootElement,
                sample.CompletionMessages, sample.Chat, sample.Timers });
        });
        Measure("Validated", () => CheckpointDocument.Write(Stream.Null, native, sample.CompletionMessages, sample.Chat, sample.Timers));
    }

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
            ExerciseCheckpointWrites(folder.FullName);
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

    private static void ExerciseCheckpointWrites(string folder)
    {
        var path = Path.Combine(folder, "resume.json");
        var unrelated = path + ".tmp";
        File.WriteAllText(path, "last good save");
        File.WriteAllText(unrelated, "keep");
        void Verify(string expected)
        {
            if (File.ReadAllText(path) != expected || File.ReadAllText(unrelated) != "keep" ||
                Directory.GetFiles(folder).Length != 2)
                throw new Exception("Checkpoint replacement changed unrelated data or left a partial file.");
        }
        try
        {
            SavedMatch.WriteCheckpoint(path, stream =>
            {
                stream.WriteByte(1);
                if (File.ReadAllText(path) != "last good save") throw new Exception("Previous save was truncated.");
                throw new IOException("simulated full disk");
            });
            throw new Exception("Failed checkpoint reported success.");
        }
        catch (IOException error) when (error.Message == "simulated full disk") { }
        Verify("last good save");
        foreach (var length in new long[] { 0, SavedMatch.MaximumBytes + 1 })
        {
            try
            {
                SavedMatch.WriteCheckpoint(path, stream => stream.SetLength(length));
                throw new Exception("Invalid checkpoint size accepted.");
            }
            catch (InvalidDataException) { }
            Verify("last good save");
        }
        var results = new string?[] { null, "result", null, null, null, null };
        var chat = new[] { new ChatEntry(1, 2, "local", "Test", "Birdsong \"&\" Δ", 10) };
        var timers = new[] { new SavedTurnTimer("local", "turn", "SetTimer", 6, 6, 1, 6001) };
        void Save(string native) => SavedMatch.WriteCheckpoint(path,
            stream => CheckpointDocument.Write(stream, native, results, chat, timers));
        foreach (var invalid in new[] { "[1]", "null", "{", "{}{}", "{\"saveData\":}" })
        {
            try { Save(invalid); throw new Exception("Malformed native state replaced a valid save."); }
            catch (Exception issue) when (issue is InvalidDataException or JsonException) { }
            Verify("last good save");
        }
        const string native = "{\"ChosenMap\":\"Lake\",\"saveData\":{\"turnNumber\":9},\"text\":\"é\"}";
        Save(native);
        var saved = JsonSerializer.Deserialize<CheckpointDocument>(File.ReadAllBytes(path));
        if (saved is not { Version: 4, Build: SavedMatch.GameBuild, Chat: not null, Timers: not null } ||
            saved.Initialization != native || !saved.Chat.SequenceEqual(chat) ||
            !saved.Timers.SequenceEqual(timers) || !saved.CompletionMessages.SequenceEqual(results))
            throw new Exception("Checkpoint lost native data, results, chat or timers.");
        SavedMatch.WriteCheckpoint(path, stream => stream.Write("next save"u8));
        Verify("next save");
        File.Delete(path);
        File.Delete(unrelated);
    }
}
