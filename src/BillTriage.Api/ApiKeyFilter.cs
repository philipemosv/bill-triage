using System.Security.Cryptography;
using System.Text;

namespace BillTriage.Api;

// Simple shared-key auth: every protected endpoint needs header X-Api-Key equal to
// configuration value Api:Key. Fails closed when the key is not configured.
public sealed class ApiKeyFilter(IConfiguration config) : IEndpointFilter
{
    public const string HeaderName = "X-Api-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var expected = config["Api:Key"];
        if (string.IsNullOrEmpty(expected))
            return Results.Problem("API key is not configured on the server.", statusCode: 503);

        var provided = context.HttpContext.Request.Headers[HeaderName].ToString();

        // Constant-time comparison, so response timing does not leak the key.
        var ok = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected));

        return ok ? await next(context) : Results.Unauthorized();
    }
}
