using System.Net;
using FleetMonitor.Api.Infrastructure.Http;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests;

[Collection("Api")]
public class HttpBasicsTests(ApiFixture api)
{
    // Note: an unknown path without a token is 401, not 404: the fallback policy (authenticated user)
    // also applies when no endpoint matches, so anonymous callers cannot map the routes.
    [Theory]
    [InlineData("/api/health", false, HttpStatusCode.OK)]
    [InlineData("/api/me", false, HttpStatusCode.Unauthorized)]
    [InlineData("/api/does-not-exist", false, HttpStatusCode.Unauthorized)]
    [InlineData("/api/does-not-exist", true, HttpStatusCode.NotFound)]
    [InlineData("/api/admin/users", true, HttpStatusCode.Forbidden)]
    public async Task Every_response_has_an_X_Trace_Id_header(string path, bool asViewer, HttpStatusCode expected)
    {
        using var client = asViewer ? await api.ClientForAsync(Personas.ViewerAnkara) : api.CreateClient();

        var response = await client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
        var traceId = Assert.Single(response.Headers.GetValues(TraceIdHeader.Name));
        Assert.False(string.IsNullOrWhiteSpace(traceId));
    }

    [Fact]
    public async Task Trace_ids_differ_per_request()
    {
        using var client = api.CreateClient();

        var first = (await client.GetAsync("/api/health")).Headers.GetValues(TraceIdHeader.Name).Single();
        var second = (await client.GetAsync("/api/health")).Headers.GetValues(TraceIdHeader.Name).Single();

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task OpenApi_document_is_served_anonymously_and_lists_the_endpoints()
    {
        using var client = api.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var paths = (await response.ReadJsonAsync()).GetProperty("paths");
        foreach (var path in new[] { "/api/auth/login", "/api/vehicles", "/api/vehicles/{id}/track", "/api/admin/vehicles" })
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI document is missing {path}");
    }
}
