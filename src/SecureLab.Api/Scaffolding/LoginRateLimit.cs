using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SecureLab.Api.Scaffolding;

// Fixed window for POST /api/auth/login only. The partition key is the client IP address:
// a user name key would let a stranger block somebody else's account.
public static class LoginRateLimit
{
    public const string PolicyName = "login";
    public const int DefaultPermitLimit = 5;
    public const int DefaultWindowSeconds = 60;

    public static void AddLoginRateLimit(this WebApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                AuthEvents.Write(context.HttpContext, "login", "rate_limited");
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(PolicyName, httpContext =>
            {
                var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
                var permitLimit = configuration.GetValue("Auth:LoginRateLimit:PermitLimit", DefaultPermitLimit);
                var windowSeconds = configuration.GetValue("Auth:LoginRateLimit:WindowSeconds", DefaultWindowSeconds);

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromSeconds(windowSeconds),
                        QueueLimit = 0
                    });
            });
        });
    }
}
