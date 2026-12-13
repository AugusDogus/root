using System.Text.Json;
using RootEngineProbe;

// Tear drives the actual C# planner, using test-only faction rules. Each
// sample returns a first proposal and a shuffle with the same constraints.
internal static class LineupSamples
{
    public static void Run()
    {
        var planner = new LineupPlanner(LineupTests.Rules(), 28);
        while (Console.ReadLine() is { } line)
        {
            using var json = JsonDocument.Parse(line);
            var request = json.RootElement;
            var slots = request.GetProperty("seats");
            if (slots.GetArrayLength() != 6) throw new InvalidDataException("A sample needs six seats.");
            var seats = slots.EnumerateArray().Select(Seat).ToArray();
            var random = new Random(request.GetProperty("seed").GetInt32());
            var first = planner.Suggest(seats, random);
            var next = first is null ? null : planner.Suggest(seats, random, first.Factions);
            Console.WriteLine(JsonSerializer.Serialize(new { first, next }));
        }
    }

    private static LineupSeat Seat(JsonElement seat) => seat.ValueKind switch
    {
        JsonValueKind.String when seat.GetString() == "guest" => new LineupSeat.Guest(),
        JsonValueKind.Number => new LineupSeat.Keep(seat.GetInt32()),
        JsonValueKind.Array => new LineupSeat.Draw(seat.EnumerateArray().Select(option => option.GetInt32()).ToArray()),
        _ => throw new InvalidDataException("Expected a guest, a pinned faction or a list of allowed factions.")
    };
}
