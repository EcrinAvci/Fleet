using System.Text.Json;

namespace FleetMonitor.Api.Tests.Infrastructure;

// Seeded users used across the access tests.
public static class Personas
{
    public const string ViewerAnkara = "viewer.ank@demo.local";
    public const string OperatorIstanbul = "operator.ist@demo.local";
    public const string OperatorAll = "operator.all@demo.local";
    public const string Admin = "admin@demo.local";
}

public static class JsonAssert
{
    public static readonly string[] FullTelemetryKeys = ["altitudeM", "speedMps", "headingDeg", "extra"];

    // The keys must be ABSENT, not merely null: a single DTO with nullable fields would fail this.
    public static void HasNoFullTelemetryKeys(JsonElement vehicle)
    {
        foreach (var key in FullTelemetryKeys)
            Assert.False(vehicle.TryGetProperty(key, out _), $"Viewer payload must not contain '{key}'.");
    }

    public static void HasFullTelemetryKeys(JsonElement vehicle)
    {
        foreach (var key in FullTelemetryKeys)
            Assert.True(vehicle.TryGetProperty(key, out _), $"Full payload must contain '{key}'.");
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }
}
