using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLab.Api.Data;
using SecureLab.Api.Data.Entities;

namespace SecureLab.Api.Tests;

public sealed class CreateIncidentTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>, IAsyncLifetime
{
    private readonly SecureLabApiFactory _factory = factory;
    private HttpClient _client = null!;

    // POST /api/incidents requires authentication, so these regression tests use a real cookie session.
    public async Task InitializeAsync() => _client = await _factory.LoginAsync("alice", TestAccounts.SeedPassword());

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    private static Dictionary<string, object?> ValidBody(string? title = null) => new()
    {
        ["title"] = title ?? $"Regression-{Guid.NewGuid():N}",
        ["description"] = "Навчальний опис",
        ["severity"] = "Low",
        ["occurredAtUtc"] = DateTimeOffset.UtcNow.AddHours(-1)
    };

    private Task<HttpResponseMessage> PostAsync(object body) =>
        _client.PostAsJsonAsync("/api/incidents", body);

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        foreach (var forbidden in new[] { "SELECT ", "Npgsql", "Password=", "SecureLab.Api", "   at " })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }

        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task AssertFieldErrorAsync(HttpResponseMessage response, string field)
    {
        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"Missing error key: {field}");
    }

    [Fact]
    public async Task Create_Valid_Returns201WithSafeResponse()
    {
        using var response = await PostAsync(ValidBody());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var names = json.EnumerateObject().Select(property => property.Name).Order().ToArray();
        Assert.Equal("createdAtUtc,id,occurredAtUtc,severity,status,title", string.Join(",", names));
        Assert.Equal("New", json.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Create_ExtraServerFields_AreIgnored()
    {
        var body = ValidBody();
        body["ownerUserId"] = DbSeeder.BobId;
        body["status"] = "Closed";
        using var response = await PostAsync(body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SecureLabDbContext>();
        var stored = await db.Incidents.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal(DbSeeder.AliceId, stored.OwnerUserId);
        Assert.Equal(IncidentStatus.New, stored.Status);
    }

    [Theory]
    [InlineData("title", "   ")]
    [InlineData("description", "")]
    [InlineData("severity", "7")]
    [InlineData("severity", "Urgent")]
    [InlineData("occurredAtUtc", null)]
    public async Task Create_InvalidField_Returns400(string field, string? value)
    {
        var body = ValidBody();
        body[field] = value;
        using var response = await PostAsync(body);
        await AssertFieldErrorAsync(response, field);
    }

    [Theory]
    [InlineData("title", 161)]
    [InlineData("description", 4001)]
    public async Task Create_TooLong_Returns400(string field, int length)
    {
        var body = ValidBody();
        body[field] = new string('a', length);
        using var response = await PostAsync(body);
        await AssertFieldErrorAsync(response, field);
    }

    [Fact]
    public async Task Create_FutureDate_Returns400_ButSmallSkewIsAllowed()
    {
        var late = ValidBody();
        late["occurredAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(10);
        using var rejected = await PostAsync(late);
        await AssertFieldErrorAsync(rejected, "occurredAtUtc");

        var skew = ValidBody();
        skew["occurredAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(2);
        using var accepted = await PostAsync(skew);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    [Fact]
    public async Task Create_NonUtcOffset_IsAccepted()
    {
        var body = ValidBody();
        body["occurredAtUtc"] = "2026-08-01T12:00:00+03:00";
        using var response = await PostAsync(body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_MalformedDate_ReturnsSafe400()
    {
        using var content = new StringContent(
            """{"title":"x","description":"y","severity":"Low","occurredAtUtc":"not-a-date"}""",
            Encoding.UTF8, "application/json");
        using var response = await _client.PostAsync("/api/incidents", content);
        await ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("High")]
    [InlineData("Critical")]
    public async Task Create_SevereDescription_Requires40CharactersAfterTrim(string severity)
    {
        var body = ValidBody();
        body["severity"] = severity;
        body["description"] = "   " + new string('a', 39) + "   ";
        using var rejected = await PostAsync(body);
        await AssertFieldErrorAsync(rejected, "description");

        body["description"] = "   " + new string('a', 40) + "   ";
        using var accepted = await PostAsync(body);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    [Fact]
    public async Task Create_DuplicateActiveTitle_Returns409()
    {
        var title = $"Regression-{Guid.NewGuid():N}";
        using var first = await PostAsync(ValidBody(title));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var second = await PostAsync(ValidBody($"  {title}  "));
        await ReadProblemAsync(second, HttpStatusCode.Conflict);

        using var otherCase = await PostAsync(ValidBody(title.ToUpperInvariant()));
        Assert.Equal(HttpStatusCode.Created, otherCase.StatusCode);
    }

    [Fact]
    public async Task Create_TitleOfClosedIncident_IsAllowed()
    {
        var title = $"Regression-{Guid.NewGuid():N}";
        using var first = await PostAsync(ValidBody(title));
        var id = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SecureLabDbContext>();
            await db.Incidents.Where(row => row.Id == id)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, IncidentStatus.Closed));
        }

        using var again = await PostAsync(ValidBody(title));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }
}
