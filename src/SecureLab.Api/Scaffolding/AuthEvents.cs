using System.Diagnostics;

namespace SecureLab.Api.Scaffolding;

// Authentication events contain only these fields. Passwords, cookies, hashes, tokens,
// headers, typed user names and request bodies are excluded on purpose.
public static class AuthEvents
{
    public const string Category = "SecureLab.Auth";

    public static void Write(HttpContext httpContext, string eventType, string result, Guid? subjectId = null)
    {
        var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Category);
        logger.LogInformation(
            "Auth event {EventType}: result {Result}, subject {SubjectId}, at {OccurredAtUtc:O}, trace {TraceId}",
            eventType, result, subjectId?.ToString() ?? "-", DateTimeOffset.UtcNow,
            Activity.Current?.Id ?? httpContext.TraceIdentifier);
    }
}
