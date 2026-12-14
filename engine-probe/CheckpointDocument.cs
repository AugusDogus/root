using System.Text.Json;
using System.Text.Json.Serialization;

namespace RootEngineProbe;

internal sealed record SavedTurnTimer(string Account, string TimerID, string Type, int WaitTime, int TotalTime, long StartedAt, long EndsAt);

internal sealed record CheckpointDocument(int Version, string Build,
    [property: JsonConverter(typeof(CheckpointDocument.NativeState))] string Initialization,
    string?[] CompletionMessages, ChatEntry[]? Chat = null, SavedTurnTimer[]? Timers = null)
{
    // Root has already serialized the complete game. Keep the native object
    // intact and let the streaming serializer reuse its pooled byte buffers.
    private sealed class NativeState : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Expected the native game state.");
            using var native = JsonDocument.ParseValue(ref reader);
            return native.RootElement.GetRawText();
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value, skipInputValidation: false);
    }

    public static void Write(Stream stream, string initialization, string?[] results, ChatEntry[] chat, SavedTurnTimer[] timers)
    {
        if (!initialization.AsSpan().TrimStart().StartsWith("{") || results.Length != 6)
            throw new InvalidDataException("The native game did not produce a six-seat checkpoint. The previous save is unchanged.");
        JsonSerializer.Serialize(stream, new CheckpointDocument(4, SavedMatch.GameBuild, initialization, results, chat, timers));
    }
}
