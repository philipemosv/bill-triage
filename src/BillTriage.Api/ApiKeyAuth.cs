using System.Security.Cryptography;
using System.Text;

namespace BillTriage.Api;

// Simple shared-key auth: every request except /health needs header X-Api-Key equal to
// configuration value Api:Key. Runs as middleware before rate limiting, so requests
// without a valid key are rejected without using up anyone's rate-limit permits.
// Fails closed when the key is not configured.
public static class ApiKeyAuth
{
    public const string HeaderName = "X-Api-Key";

    public static IApplicationBuilder UseApiKeyAuth(this IApplicationBuilder app, IConfiguration config) =>
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
            {
                await next(ctx);
                return;
            }

            var expected = config["Api:Key"];
            if (string.IsNullOrEmpty(expected))
            {
                await Results.Problem("API key is not configured on the server.", statusCode: 503).ExecuteAsync(ctx);
                return;
            }

            var provided = ctx.Request.Headers[HeaderName].ToString();
            // Constant-time comparison, so response timing does not leak the key.
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected)))
            {
                await Results.Unauthorized().ExecuteAsync(ctx);
                return;
            }

            await next(ctx);
        });
}
