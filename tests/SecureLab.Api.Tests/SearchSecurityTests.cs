using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SecureLab.Api.Tests;

public sealed class SearchSecurityTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>, IAsyncLifetime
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

    private async Task<List<JsonElement>> SearchAsync(string q, string? sortBy = null)
    {
        var url = $"/api/incidents/search?q={Uri.EscapeDataString(q)}";
        if (sortBy is not null)
        {
            url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
        }

        using var response = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<JsonElement>>())!;
    }

    private static string Text(JsonElement item, string name) => item.GetProperty(name).GetString()!;

    [Fact]
    public async Task Search_ControlInput_DoesNotWidenResults()
    {
        Assert.Empty(await SearchAsync("zz-no-match"));
        Assert.Empty(await SearchAsync("zz-no-match' OR TRUE -- "));
    }

    [Theory]
    [InlineData("USB", "20000000-0000-0000-0000-000000000005")]
    [InlineData("комп'ютерного", "20000000-0000-0000-0000-000000000003")]
    [InlineData("O'Brien", "20000000-0000-0000-0000-000000000004")]
    public async Task Search_LegitimateValue_FindsSeededRecord(string q, string expectedId)
    {
        var items = await SearchAsync(q);
        Assert.Contains(items, item => Text(item, "id") == expectedId);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("\\")]
    [InlineData("'")]
    public async Task Search_SpecialCharacter_IsMatchedLiterally(string q)
    {
        var items = await SearchAsync(q);
        Assert.All(items, item => Assert.True(
            Text(item, "title").Contains(q) || Text(item, "description").Contains(q)));
    }

    [Fact]
    public async Task Search_LikeMetacharacters_AreNotWildcards()
    {
        var marker = $"Lit-{Guid.NewGuid():N}";
        using var created = await _client.PostAsJsonAsync("/api/incidents", new
        {
            title = marker + @" 100%_a\b",
            description = "Навчальний опис",
            severity = "Low",
            occurredAtUtc = DateTimeOffset.UtcNow.AddHours(-1)
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        Assert.Single(await SearchAsync(marker + @" 100%_a\b"));
        Assert.Empty(await SearchAsync(marker + " 1%a"));
        Assert.Empty(await SearchAsync(marker + " 1_0"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("createdAtUtc")]
    public async Task Search_DefaultSort_IsNewestFirst(string? sortBy)
    {
        var dates = (await SearchAsync("", sortBy))
            .Select(item => item.GetProperty("createdAtUtc").GetDateTimeOffset())
            .ToList();
        Assert.NotEmpty(dates);
        Assert.True(dates.Zip(dates.Skip(1)).All(pair => pair.First >= pair.Second));
    }

    [Theory]
    [InlineData("severity", "severity", "Critical,High,Medium,Low")]
    [InlineData("status", "status", "New,Triaged,InProgress,Resolved,Closed")]
    public async Task Search_AllowedSort_UsesDomainOrder(string sortBy, string field, string order)
    {
        var ranks = order.Split(',').ToList();
        var actual = (await SearchAsync("", sortBy)).Select(item => ranks.IndexOf(Text(item, field))).ToList();
        Assert.NotEmpty(actual);
        Assert.True(actual.Zip(actual.Skip(1)).All(pair => pair.First <= pair.Second));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("created_at_utc DESC")]
    [InlineData("Severity")]
    public async Task Search_UnknownSort_Returns400(string sortBy)
    {
        using var response = await _client.GetAsync(
            $"/api/incidents/search?q=USB&sortBy={Uri.EscapeDataString(sortBy)}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty("sortBy", out _));
    }
}
