using System.Text.Json;

namespace RootEngineProbe;

internal sealed record SeatStatus(int Seat, string Name, string State, bool Ready);

internal sealed class MatchLobby
{
    private static readonly HashSet<string> DefaultPlayerNames = Enumerable.Range(1, 6)
        .Select(index => $"passandplay.defaultplayer{index}.name").ToHashSet(StringComparer.Ordinal);

    // Local saves can retain a localization key, even after seats shuffle.
    // Keep the original name and account intact in the save and on the wire.
    public static string DisplayName(string name, int seat) =>
        string.IsNullOrWhiteSpace(name) || DefaultPlayerNames.Contains(name) ? $"Player {seat}" : name;

    private readonly Func<long> milliseconds;
    private readonly long?[] seen = new long?[6];
    private readonly bool[] ready = new bool[6];
    private readonly string[] names = Enumerable.Repeat("", 6).ToArray();
    public MatchLobby(Func<long>? clock = null) => milliseconds = clock ?? (() => Environment.TickCount64);
    public static SeatStatus[] Parse(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 6)
            throw new InvalidDataException("The host returned an invalid table roster. Install the same mod release as the host.");
        var seats = value.Deserialize<SeatStatus[]>() ?? throw new InvalidDataException("The host returned an empty table roster.");
        for (var index = 0; index < seats.Length; index++)
            if (seats[index] is not { } seat || seat.Seat != index + 1 || seat.Name is null || seat.Name.Length > 160 || seat.Name.Any(char.IsControl) ||
                seat.State is not ("Waiting" or "Connected" or "Disconnected" or "Clockwork bot" or "AI · Easy" or "AI · Medium" or "AI · Hard" or "Resigned"))
                throw new InvalidDataException("The host returned invalid seat details. Rejoin using the same mod release as the host.");
        return seats;
    }
    public static string CleanName(string value)
    {
        var result = new System.Text.StringBuilder(64);
        foreach (var rune in value.EnumerateRunes())
        {
            if (System.Text.Rune.IsControl(rune)) continue;
            if (result.Length + rune.Utf16SequenceLength > 64) break;
            result.Append(rune);
        }
        return result.ToString();
    }
    public void SetName(int seat, string name)
    {
        if (names[seat] != name) ready[seat] = false;
        names[seat] = name;
    }
    public void Clear(int seat)
    {
        names[seat] = "";
        ready[seat] = false;
        seen[seat] = default;
    }
    public void Touch(int seat) => seen[seat] = milliseconds();
    public bool Connected(int seat) => seen[seat] is { } last && milliseconds() - last <= 15_000;
    public void SetReady(int seat, bool value) { ready[seat] = value; Touch(seat); }
    public SeatStatus[] Status(MatchSetup setup, Func<int, bool> resigned) => Enumerable.Range(0, 6).Select(seat =>
        new SeatStatus(seat + 1, MatchSetup.FactionName(setup.Factions[seat]) + (string.IsNullOrEmpty(names[seat]) ? "" : $": {names[seat]}"),
            MatchSetup.IsClockwork(setup.Factions[seat]) ? "Clockwork bot"
            : setup.AI[seat] is { } difficulty ? $"AI · {difficulty}" : resigned(seat) ? "Resigned"
            : seen[seat] is null ? "Waiting" : Connected(seat) ? "Connected" : "Disconnected",
            ready[seat])).ToArray();
}
