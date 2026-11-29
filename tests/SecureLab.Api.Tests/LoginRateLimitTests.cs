using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace SecureLab.Api.Tests;

public sealed class LoginRateLimitTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>
{
    [Fact]
    public async Task Login_OverLimit_Returns429_AndRecoversAfterWindow()
    {
        const int permitLimit = 3;
        const int windowSeconds = 5;
        // A separate host has its own counters, so other tests are not affected.
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Auth:LoginRateLimit:PermitLimit", permitLimit.ToString());
            builder.UseSetting("Auth:LoginRateLimit:WindowSeconds", windowSeconds.ToString());
        });
        using var client = host.CreateHttpsClient();
        var wrongPassword = TestAccounts.NewPassword();

        for (var attempt = 0; attempt < permitLimit; attempt++)
        {
            using var accepted = await client.PostLoginAsync("alice", wrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, accepted.StatusCode);
        }

        // Rejected for an existing and for an unknown account alike, even with the right password.
        foreach (var (userName, password) in new[]
                 { ("alice", TestAccounts.SeedPassword()), ("nobody", wrongPassword) })
        {
            using var rejected = await client.PostLoginAsync(userName, password);
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
            Assert.False(rejected.Headers.Contains("Set-Cookie"));
            var text = await rejected.Content.ReadAsStringAsync();
            Assert.DoesNotContain(userName, text, StringComparison.OrdinalIgnoreCase);
        }

        await Task.Delay(TimeSpan.FromSeconds(windowSeconds) + TimeSpan.FromMilliseconds(500));

        using var recovered = await client.PostLoginAsync("alice", TestAccounts.SeedPassword());
        Assert.Equal(HttpStatusCode.NoContent, recovered.StatusCode);
    }
}
