using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SecureLab.Api.Tests;

public sealed class SecureLabApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // Test clients have no IP address and share one partition, so regular tests need a high limit.
        // LoginRateLimitTests creates its own host with a small limit.
        builder.UseSetting("Auth:LoginRateLimit:PermitLimit", "1000");
    }
}
