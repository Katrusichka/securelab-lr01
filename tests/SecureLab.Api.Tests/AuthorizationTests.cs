using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLab.Api.Data;

namespace SecureLab.Api.Tests;

public sealed class AuthorizationTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>
{
    private static Dictionary<string, object?> IncidentBody(string title) => new()
    {
        ["title"] = title,
        ["description"] = "Навчальний опис",
        ["severity"] = "Low",
        ["occurredAtUtc"] = DateTimeOffset.UtcNow.AddHours(-1)
    };

    private static void AssertSafe401(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Empty(response.Headers.WwwAuthenticate);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private async Task<T> QueryDbAsync<T>(Func<SecureLabDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<SecureLabDbContext>());
    }

    [Fact]
    public async Task A01_Anonymous_ProtectedEndpoints_Return401()
    {
        using var client = factory.CreateHttpsClient();
        var title = $"Anon-{Guid.NewGuid():N}";

        using var create = await client.PostAsJsonAsync("/api/incidents", IncidentBody(title));
        AssertSafe401(create);
        Assert.False(await QueryDbAsync(db => db.Incidents.AnyAsync(row => row.Title == title)));

        // A claimed identifier in a header is not an authentication proof.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("X-Demo-UserId", DbSeeder.BobId.ToString());
        using var me = await client.SendAsync(request);
        AssertSafe401(me);
    }

    [Fact]
    public async Task A02_Login_ThenMe_ReturnsOnlySafeFieldsOfCurrentUser()
    {
        using var client = await factory.LoginAsync("bob", TestAccounts.SeedPassword());

        using var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var names = json.EnumerateObject().Select(property => property.Name).Order().ToArray();
        Assert.Equal("displayName,userId,userName", string.Join(",", names));
        Assert.Equal(DbSeeder.BobId, json.GetProperty("userId").GetGuid());
        Assert.Equal("bob", json.GetProperty("userName").GetString());
    }

    [Fact]
    public async Task A03_ValidCookie_WithOtherUserIdHeader_MeIsUnchanged()
    {
        using var client = await factory.LoginAsync("alice", TestAccounts.SeedPassword());

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("X-Demo-UserId", DbSeeder.BobId.ToString());
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(DbSeeder.AliceId, json.GetProperty("userId").GetGuid());
        Assert.Equal("alice", json.GetProperty("userName").GetString());
    }

    [Fact]
    public async Task A04_CreateWithoutOwner_OwnerComesFromPrincipal()
    {
        using var client = await factory.LoginAsync("bob", TestAccounts.SeedPassword());

        using var response = await client.PostAsJsonAsync("/api/incidents", IncidentBody($"Own-{Guid.NewGuid():N}"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var owner = await QueryDbAsync(db =>
            db.Incidents.Where(row => row.Id == id).Select(row => row.OwnerUserId).SingleAsync());
        Assert.Equal(DbSeeder.BobId, owner);
    }

    [Fact]
    public async Task A06_AfterLogout_ProtectedRequests_Return401()
    {
        using var client = await factory.LoginAsync("alice", TestAccounts.SeedPassword());
        using var before = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        using var logout = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using var me = await client.GetAsync("/api/me");
        AssertSafe401(me);
        using var create = await client.PostAsJsonAsync("/api/incidents", IncidentBody($"Out-{Guid.NewGuid():N}"));
        AssertSafe401(create);
    }

    [Fact]
    public async Task A07_UnknownUser_And_WrongPassword_HaveSameExternalResult()
    {
        using var client = factory.CreateHttpsClient();
        var wrongPassword = TestAccounts.NewPassword();

        using var unknown = await client.PostLoginAsync($"nobody-{Guid.NewGuid():N}"[..20], wrongPassword);
        using var wrong = await client.PostLoginAsync("alice", wrongPassword);

        AssertSafe401(unknown);
        AssertSafe401(wrong);
        Assert.False(unknown.Headers.Contains("Set-Cookie"));
        Assert.False(wrong.Headers.Contains("Set-Cookie"));
        Assert.Equal(await StableProblemAsync(unknown), await StableProblemAsync(wrong));
    }

    // All JSON properties except traceId, which is diagnostic and differs between requests.
    private static async Task<string> StableProblemAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return string.Join(";", json.EnumerateObject()
            .Where(property => property.Name != "traceId")
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => $"{property.Name}={property.Value.GetRawText()}"));
    }

    [Fact]
    public async Task A05_ForgedOwnerUserId_IsIgnored_OwnerComesFromPrincipal()
    {
        using var client = await factory.LoginAsync("bob", TestAccounts.SeedPassword());
        var body = IncidentBody($"Forged-{Guid.NewGuid():N}");
        body["ownerUserId"] = DbSeeder.AliceId;

        using var response = await client.PostAsJsonAsync("/api/incidents", body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var owner = await QueryDbAsync(db =>
            db.Incidents.Where(row => row.Id == id).Select(row => row.OwnerUserId).SingleAsync());
        Assert.Equal(DbSeeder.BobId, owner);
    }
}
