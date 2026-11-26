using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Vehicles;

[Collection("Api")]
public class FleetsTests(ApiFixture api)
{
    [Theory]
    [InlineData(Personas.ViewerAnkara, new[] { "Ankara" })]
    [InlineData(Personas.OperatorIstanbul, new[] { "Istanbul" })]
    [InlineData(Personas.OperatorAll, new[] { "Ankara", "Istanbul" })]
    [InlineData(Personas.Admin, new[] { "Ankara", "Istanbul" })]
    public async Task Lists_only_visible_fleets(string email, string[] expected)
    {
        using var client = await api.ClientForAsync(email);

        var fleets = await (await client.GetAsync("/api/fleets")).ReadJsonAsync();

        Assert.Equal(expected, fleets.EnumerateArray().Select(f => f.GetProperty("name").GetString()));
    }
}
