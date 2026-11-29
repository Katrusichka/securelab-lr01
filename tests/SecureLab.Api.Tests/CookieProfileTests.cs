using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SecureLab.Api.Tests;

public sealed class CookieProfileTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>
{
    private const string CookiePrefix = ".AspNetCore.Identity.Application=";

    // Returns only the attributes of the authentication cookie. The value is never read into a message.
    private static async Task<string[]> LoginCookieAttributesAsync(WebApplicationFactory<Program> host, string baseAddress)
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseAddress), AllowAutoRedirect = false, HandleCookies = false
        });
        using var response = await client.PostLoginAsync("alice", TestAccounts.SeedPassword());
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var matching = response.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith(CookiePrefix, StringComparison.Ordinal))
            .ToArray();
        Assert.True(matching.Length == 1);
        return matching[0].Split(';').Skip(1).Select(part => part.Trim().ToLowerInvariant()).ToArray();
    }

    [Fact]
    public async Task Development_Https_CookieIsSecureHttpOnlyLax()
    {
        var attributes = await LoginCookieAttributesAsync(factory, "https://localhost");

        Assert.Contains("secure", attributes);
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=lax", attributes);
    }

    [Fact]
    public async Task Development_Http_CookieHasNoSecure_LocalBoundary()
    {
        var attributes = await LoginCookieAttributesAsync(factory, "http://localhost");

        Assert.DoesNotContain("secure", attributes);
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=lax", attributes);
    }

    [Fact]
    public async Task ProductionProfile_CookieIsAlwaysSecure()
    {
        var connectionString = factory.Services.GetRequiredService<IConfiguration>()
            .GetConnectionString("SecureLab")!;
        using var production = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:SecureLab", connectionString);
        });

        // Even over plain HTTP the production profile marks the cookie as Secure.
        var attributes = await LoginCookieAttributesAsync(production, "http://localhost");

        Assert.Contains("secure", attributes);
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=lax", attributes);
    }
}
