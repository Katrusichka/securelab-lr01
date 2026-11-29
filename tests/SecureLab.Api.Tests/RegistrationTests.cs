using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SecureLab.Api.Data;
using SecureLab.Api.Data.Entities;

namespace SecureLab.Api.Tests;

public sealed class RegistrationTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>
{
    private static Dictionary<string, object?> NewRegistration()
    {
        var userName = "reg" + Guid.NewGuid().ToString("N")[..8];
        return new()
        {
            ["userName"] = userName,
            ["email"] = $"{userName}@example.test",
            ["displayName"] = "Студент 01",
            ["password"] = TestAccounts.NewPassword()
        };
    }

    private async Task<T> WithUsersAsync<T>(Func<UserManager<ApplicationUser>, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>());
    }

    [Fact]
    public async Task T01_Register_Valid_Returns201_SafeResponse_ServerAssignsIdAndRole()
    {
        using var client = factory.CreateHttpsClient();
        var body = NewRegistration();
        var forgedId = Guid.NewGuid();
        body["id"] = forgedId;
        body["role"] = DbSeeder.AdministratorRole;

        using var response = await client.PostAsJsonAsync("/api/auth/register", body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var names = json.EnumerateObject().Select(property => property.Name).Order().ToArray();
        Assert.Equal("displayName,id,userName", string.Join(",", names));
        var id = json.GetProperty("id").GetGuid();
        Assert.NotEqual(forgedId, id);

        var roles = await WithUsersAsync(async users =>
            await users.GetRolesAsync((await users.FindByIdAsync(id.ToString()))!));
        Assert.Equal(DbSeeder.ReporterRole, Assert.Single(roles));
        var storedAsPlainText = await WithUsersAsync(async users =>
            (await users.FindByIdAsync(id.ToString()))!.PasswordHash == (string)body["password"]!);
        Assert.False(storedAsPlainText);
    }

    [Fact]
    public async Task T02_Register_Duplicate_Returns409_WithSameBodyForNameAndEmail()
    {
        using var client = factory.CreateHttpsClient();
        var original = NewRegistration();
        using var first = await client.PostAsJsonAsync("/api/auth/register", original);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var sameName = NewRegistration();
        sameName["userName"] = original["userName"];
        var sameEmail = NewRegistration();
        sameEmail["email"] = original["email"];

        var details = new List<string?>();
        foreach (var body in new[] { original, sameName, sameEmail })
        {
            using var response = await client.PostAsJsonAsync("/api/auth/register", body);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            details.Add(problem.GetProperty("detail").GetString());
        }

        Assert.Single(details.Distinct());
    }

    [Theory]
    [InlineData("userName", "bad name")]
    [InlineData("email", "not-an-email")]
    [InlineData("displayName", "long")]
    [InlineData("password", "short")]
    [InlineData("password", null)]
    public async Task T02_Register_Invalid_ReturnsSafe400_AndCreatesNoAccount(string field, string? value)
    {
        using var client = factory.CreateHttpsClient();
        var body = NewRegistration();
        var userName = (string)body["userName"]!;
        // "long" stands for a display name one character longer than the database column.
        body[field] = value == "long" ? new string('a', 121) : value;

        using var response = await client.PostAsJsonAsync("/api/auth/register", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", text, StringComparison.OrdinalIgnoreCase);
        var exists = await WithUsersAsync(async users =>
            await users.FindByNameAsync(userName) is not null
            || await users.FindByEmailAsync($"{userName}@example.test") is not null);
        Assert.False(exists);
    }
}
