using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SecureLab.Api.Tests;

// Shared test helpers. No password is stored in the repository or printed in failure messages.
internal static class TestAccounts
{
    public static string SeedPassword() => Environment.GetEnvironmentVariable("SeedUsers__Password")
        ?? throw new InvalidOperationException("Set local SeedUsers__Password outside Git.");

    // A new random password on every run; the prefix satisfies the Identity password policy.
    public static string NewPassword() => $"Aa1!{Guid.NewGuid():N}";

    public static HttpClient CreateHttpsClient(this WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true
        });

    public static Task<HttpResponseMessage> PostLoginAsync(this HttpClient client, string userName, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new { userName, password });
}
