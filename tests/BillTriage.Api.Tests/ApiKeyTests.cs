using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BillTriage.Api.Tests;

// These requests are rejected before any database access, so no database is needed.
public class ApiKeyTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient ClientWithServerKey(string? serverKey) =>
        factory.WithWebHostBuilder(b => b.UseSetting("Api:Key", serverKey)).CreateClient();

    [Fact]
    public async Task Missing_key_returns_401()
    {
        var client = ClientWithServerKey("test-key");

        var response = await client.GetAsync("/units/1/bills", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_key_returns_401()
    {
        var client = ClientWithServerKey("test-key");
        client.DefaultRequestHeaders.Add("X-Api-Key", "wrong");

        var response = await client.GetAsync("/units/1/bills", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Server_without_key_fails_closed_with_503()
    {
        var client = ClientWithServerKey("");
        client.DefaultRequestHeaders.Add("X-Api-Key", "");

        var response = await client.GetAsync("/units/1/bills", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
