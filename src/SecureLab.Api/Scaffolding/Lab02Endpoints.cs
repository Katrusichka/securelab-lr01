using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SecureLab.Api.Data;
using SecureLab.Api.Data.Entities;

namespace SecureLab.Api.Scaffolding;

// Навчальний старт ЛР 02. Запускати лише з локальними штучними даними.
public static class Lab02Endpoints
{
    private const string LikeEscape = "\\";
    private const int SearchLimit = 50;
    private const int TitleMaxLength = 160;
    private const int DescriptionMaxLength = 4000;
    private const int SevereDescriptionMinLength = 40;
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromMinutes(5);

    public static void MapLab02Endpoints(this WebApplication app)
    {
        app.MapGet("/api/incidents/search", SearchIncidentsAsync)
            .WithName("SearchIncidents")
            .ProducesValidationProblem();
        app.MapPost("/api/incidents", CreateIncidentAsync)
            .WithName("CreateIncident")
            .RequireAuthorization()
            .Produces<CreatedIncidentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> SearchIncidentsAsync(
        string? q, string? sortBy, SecureLabDbContext db, CancellationToken ct)
    {
        // q is only a value: LIKE metacharacters are escaped and EF Core sends the pattern as a parameter.
        var pattern = $"%{EscapeLike(q ?? "")}%";
        var query = db.Incidents
            .AsNoTracking()
            .Where(row => EF.Functions.ILike(row.Title, pattern, LikeEscape)
                || EF.Functions.ILike(row.Description, pattern, LikeEscape));

        // sortBy selects query structure: only server-defined expressions are allowed.
        IOrderedQueryable<Incident>? ordered = sortBy switch
        {
            null or "" or "createdAtUtc" => query.OrderByDescending(row => row.CreatedAtUtc),
            "severity" => query
                .OrderBy(row => row.Severity == IncidentSeverity.Critical ? 0
                    : row.Severity == IncidentSeverity.High ? 1
                    : row.Severity == IncidentSeverity.Medium ? 2 : 3)
                .ThenByDescending(row => row.CreatedAtUtc),
            "status" => query
                .OrderBy(row => row.Status == IncidentStatus.New ? 0
                    : row.Status == IncidentStatus.Triaged ? 1
                    : row.Status == IncidentStatus.InProgress ? 2
                    : row.Status == IncidentStatus.Resolved ? 3 : 4)
                .ThenByDescending(row => row.CreatedAtUtc),
            _ => null
        };

        if (ordered is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["sortBy"] = ["Допустимі значення: createdAtUtc, severity, status."]
            });
        }

        var rows = await ordered.ThenBy(row => row.Id).Take(SearchLimit).ToListAsync(ct);
        return Results.Ok(rows.Select(row => new
        {
            row.Id, row.Title, row.Description,
            Severity = row.Severity.ToString(), Status = row.Status.ToString(), row.CreatedAtUtc
        }));
    }

    private static string EscapeLike(string value) => value
        .Replace("\\", "\\\\")
        .Replace("%", "\\%")
        .Replace("_", "\\_");

    private static async Task<IResult> CreateIncidentAsync(
        CreateIncidentRequest request, ClaimsPrincipal principal, SecureLabDbContext db, CancellationToken ct)
    {
        // The owner comes only from the verified principal; the request DTO has no owner field.
        if (!principal.TryGetUserId(out var ownerUserId))
        {
            return Results.Unauthorized();
        }

        var now = DateTimeOffset.UtcNow;
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors["title"] = ["Поле title є обов'язковим."];
        }
        else if (request.Title.Trim().Length > TitleMaxLength)
        {
            errors["title"] = [$"Довжина title не може перевищувати {TitleMaxLength} символів."];
        }

        if (string.IsNullOrWhiteSpace(request.Description))
        {
            errors["description"] = ["Поле description є обов'язковим."];
        }
        else if (request.Description.Trim().Length > DescriptionMaxLength)
        {
            errors["description"] = [$"Довжина description не може перевищувати {DescriptionMaxLength} символів."];
        }

        if (request.OccurredAtUtc is null)
        {
            errors["occurredAtUtc"] = ["Поле occurredAtUtc є обов'язковим."];
        }
        else if (request.OccurredAtUtc.Value > now + AllowedClockSkew)
        {
            errors["occurredAtUtc"] = ["Дата не може випереджати час сервера більш ніж на 5 хвилин."];
        }

        if (!Enum.TryParse<IncidentSeverity>(request.Severity, ignoreCase: true, out var severity)
            || !Enum.IsDefined(severity))
        {
            errors["severity"] = ["Допустимі значення: Low, Medium, High, Critical."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var title = request.Title!.Trim();
        var description = request.Description!.Trim();

        if (severity is IncidentSeverity.High or IncidentSeverity.Critical
            && description.Length < SevereDescriptionMinLength)
        {
            errors["description"] =
                [$"Для High і Critical опис має містити щонайменше {SevereDescriptionMinLength} символів."];
            return Results.ValidationProblem(errors);
        }

        // Case-sensitive comparison; only Closed incidents do not block a new one.
        // Residual risk: without a unique index two parallel requests could both pass this check.
        var duplicateExists = await db.Incidents.AnyAsync(
            row => row.Title == title && row.Status != IncidentStatus.Closed, ct);
        if (duplicateExists)
        {
            return Results.Problem(
                title: "Конфлікт предметного стану",
                detail: "Незакритий інцидент із такою назвою вже існує.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Id, owner, status and audit timestamps are assigned only by the server.
        var incident = new Incident
        {
            Id = Guid.NewGuid(),
            OwnerUserId = ownerUserId,
            Title = title,
            Description = description,
            Severity = severity,
            Status = IncidentStatus.New,
            OccurredAtUtc = request.OccurredAtUtc!.Value.ToUniversalTime(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Incidents.Add(incident);
        await db.SaveChangesAsync(ct);

        return Results.Created(
            $"/api/incidents/{incident.Id}",
            new CreatedIncidentResponse(
                incident.Id,
                incident.Title,
                incident.Severity.ToString(),
                incident.Status.ToString(),
                incident.OccurredAtUtc,
                incident.CreatedAtUtc));
    }
}

public sealed record CreateIncidentRequest(
    string? Title, string? Description, string? Severity, DateTimeOffset? OccurredAtUtc);

public sealed record CreatedIncidentResponse(
    Guid Id, string Title, string Severity, string Status,
    DateTimeOffset OccurredAtUtc, DateTimeOffset CreatedAtUtc);
