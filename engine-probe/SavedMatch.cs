using System.Text.Json;
using System.Text.Json.Serialization;

namespace RootEngineProbe;

// Only read the fields the picker needs. Root loads and validates the private
// board, players, cards, chat and timers only after the host selects a save.
internal sealed record SavedMatch(string Name, DateTime LastPlayed, string Description, string? Problem = null)
{
    public const string GameBuild = "22238765";
    public const long MaximumBytes = 64 * 1024 * 1024;
    public static bool Compatible(int version, string? build) => version is 1 or 2 or 3 or 4 && build == GameBuild;

    private sealed record Preview(int Version, string? Build, Settings? Initialization, string?[]? CompletionMessages);
    private sealed record Settings(string? ChosenMap, string? ChosenDeck, [property: JsonPropertyName("saveData")] Progress? Progress);
    private sealed record Progress([property: JsonPropertyName("turnNumber")] int? Turn);

    // Stage in the same directory so replacing the previous save is atomic.
    // CreateNew gives this writer exclusive ownership of its temporary file,
    // even if an interrupted launch left a .tmp or a link beside this match.
    public static void WriteCheckpoint(string path, Action<Stream> serialize)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new InvalidDataException("Checkpoint path has no directory.");
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".root-{Guid.NewGuid():N}.tmp");
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            {
                serialize(file);
                if (file.Length is 0 or > MaximumBytes)
                    throw new InvalidDataException("The new checkpoint is empty or exceeds 64 MiB. The previous save is unchanged.");
                file.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public static string[] List(string data)
    {
        var directory = new DirectoryInfo(Path.Combine(data, "saves"));
        if (!directory.Exists) return Array.Empty<string>();
        return directory.EnumerateFiles("*.json")
            .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => file.Name).ToArray();
    }

    public static SavedMatch Read(string data, string name)
    {
        var modified = default(DateTime);
        SavedMatch Unavailable(string reason) => new(name, modified, "Unavailable", reason);
        try
        {
            var file = new FileInfo(PrivateSession.SavePath(data, name));
            modified = file.LastWriteTime;
            if (file.Length > MaximumBytes) return Unavailable("This match exceeds the 64 MiB save limit.");
            using var stream = file.OpenRead();
            var preview = JsonSerializer.Deserialize<Preview>(stream);
            if (preview is null || !Compatible(preview.Version, preview.Build))
                return Unavailable("This match needs a different version of Root or the mod.");
            if (preview.Initialization is not { } settings || preview.CompletionMessages is not { Length: 6 } results)
                return Unavailable("This file is missing the six-player match details.");
            var map = settings.ChosenMap switch
            {
                "Fall" => "Autumn", "Winter" => "Winter", "Lake" => "Lake", "Mountain" => "Mountain", _ => "Root"
            };
            var deck = settings.ChosenDeck switch
            {
                "ExilesAndPartisans" => " · Exiles & Partisans", "Standard" => " · Standard", _ => ""
            };
            var progress = results[0] is not null ? "Complete" : settings.Progress?.Turn switch
            {
                0 => "Setup", > 0 and var turn => $"Turn {turn}", _ => "In progress"
            };
            return new(name, modified, $"{map}{deck} · {progress}");
        }
        catch (JsonException) { return Unavailable("This save is incomplete or damaged."); }
        catch (Exception issue) when (issue is IOException or InvalidDataException or UnauthorizedAccessException)
        { return Unavailable("Root could not read this file. Check that the save is still available."); }
    }
}
