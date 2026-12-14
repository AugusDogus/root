using System.Text.Json;
using RootEngineProbe;

internal static class SupportDiagnosticsTests
{
    public static void Run()
    {
        using var report = JsonDocument.Parse(SupportDiagnostics.Create("WindowsPlayer", "2.1.5", "2022.3.62f1", 1920, 1080, true, false, "error"));
        var expected = new[] { "product", "version", "supportedBuild", "platform", "gameVersion", "unityVersion", "width", "height", "playing", "hosting", "screen", "privatePlaytestContent", "steamOverlayEnabled", "steamOverlayOpened" };
        if (!report.RootElement.EnumerateObject().Select(property => property.Name).OrderBy(name => name).SequenceEqual(expected.OrderBy(name => name)))
            throw new Exception("Support report must contain only the approved public fields.");
        if (report.RootElement.GetProperty("hosting").GetBoolean() || report.RootElement.GetProperty("height").GetInt32() != 1080)
            throw new Exception("Support report does not describe the current client.");
        if (report.RootElement.GetProperty("steamOverlayEnabled").ValueKind != JsonValueKind.Null)
            throw new Exception("Unavailable Steam overlay status must remain unknown.");
        foreach (var enabled in new[] { false, true })
        {
            using var status = JsonDocument.Parse(SupportDiagnostics.Create("WindowsPlayer", "2.1.5", "2022.3.62f1", 1920, 1080, true, false, "error", enabled));
            if (status.RootElement.GetProperty("steamOverlayEnabled").GetBoolean() != enabled)
                throw new Exception("Support report changed the Steam overlay status.");
            if (status.RootElement.GetProperty("steamOverlayOpened").GetBoolean())
                throw new Exception("Availability alone cannot establish that the overlay opened.");
        }
    }
}
