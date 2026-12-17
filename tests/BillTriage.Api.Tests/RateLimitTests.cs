using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BillTriage.Api.Tests;

public class RateLimitTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Triage_is_rate_limited_per_minute()
    {
        var ct = TestContext.Current.CancellationToken;
        // No model key configured: allowed requests stop at 503 before any database or model call.
        var client = factory.WithWebHostBuilder(b => b
                .UseSetting("Api:Key", "test-key")
                .UseSetting("AI:ApiKey", "")
                .UseSetting("RateLimit:TriagePerMinute", "2"))
            .CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "test-key");

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            statuses.Add((await client.PostAsync("/bills/1/triage", null, ct)).StatusCode);

        Assert.Equal([HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task Path_casing_does_not_bypass_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = Client("2");

        await client.PostAsync("/bills/1/triage", null, ct);
        await client.PostAsync("/bills/1/TRIAGE", null, ct);
        var third = await client.PostAsync("/BILLS/1/Triage", null, ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Requests_without_key_do_not_use_up_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        // One server, two clients, so both share the same limiter.
        var server = factory.WithWebHostBuilder(b => b
            .UseSetting("Api:Key", "test-key").UseSetting("AI:ApiKey", "").UseSetting("RateLimit:TriagePerMinute", "1"));
        var anonymous = server.CreateClient();
        var owner = server.CreateClient();
        owner.DefaultRequestHeaders.Add("X-Api-Key", "test-key");

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/bills/1/triage", null, ct)).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await owner.PostAsync("/bills/1/triage", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await owner.PostAsync("/bills/1/triage", null, ct)).StatusCode);
    }

    private HttpClient Client(string perMinute)
    {
        var client = factory.WithWebHostBuilder(b => b
                .UseSetting("Api:Key", "test-key")
                .UseSetting("AI:ApiKey", "")
                .UseSetting("RateLimit:TriagePerMinute", perMinute))
            .CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "test-key");
        return client;
    }

    [Fact]
    public async Task Other_endpoints_are_not_rate_limited()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = factory.WithWebHostBuilder(b => b.UseSetting("RateLimit:TriagePerMinute", "1")).CreateClient();

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", ct)).StatusCode);
    }
}
