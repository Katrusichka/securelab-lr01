using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SecureLab.Api.Tests;

public sealed class AuthEventsTests(SecureLabApiFactory factory) : IClassFixture<SecureLabApiFactory>
{
    private sealed class CapturingProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception) + exception);

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task AuthFlow_WritesEvents_WithoutCredentials()
    {
        var capture = new CapturingProvider();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(capture)));
        using var client = host.CreateHttpsClient();
        var userName = "evt" + Guid.NewGuid().ToString("N")[..8];
        var password = TestAccounts.NewPassword();
        var wrongPassword = TestAccounts.NewPassword();

        using var register = await client.PostAsJsonAsync("/api/auth/register",
            new { userName, email = $"{userName}@example.test", displayName = "Події", password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        using var failed = await client.PostLoginAsync(userName, wrongPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        using var succeeded = await client.PostLoginAsync(userName, password);
        Assert.Equal(HttpStatusCode.NoContent, succeeded.StatusCode);
        using var logout = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var messages = capture.Messages.ToArray();
        foreach (var expected in new[]
                 {
                     "Auth event register: result succeeded", "Auth event login: result failed",
                     "Auth event login: result succeeded", "Auth event logout: result succeeded"
                 })
        {
            Assert.True(Array.Exists(messages, message => message.StartsWith(expected, StringComparison.Ordinal)), expected);
        }

        // Boolean assertions keep the secret out of a failure message.
        Assert.False(Array.Exists(messages, message => message.Contains(password, StringComparison.Ordinal)));
        Assert.False(Array.Exists(messages, message => message.Contains(wrongPassword, StringComparison.Ordinal)));
        Assert.False(Array.Exists(messages,
            message => message.Contains(".AspNetCore.Identity.Application=", StringComparison.Ordinal)));
    }
}
