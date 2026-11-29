using Microsoft.EntityFrameworkCore;
using SecureLab.Api.Data;
using SecureLab.Api.Data.Entities;

namespace SecureLab.Api.Scaffolding;

// Навчальний старт ЛР 02. Запускати лише з локальними штучними даними.
public static class Lab02Endpoints
{
    private const int TitleMaxLength = 160;
    private const int DescriptionMaxLength = 4000;
    private const int SevereDescriptionMinLength = 40;
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromMinutes(5);

    public static void MapLab02Endpoints(this WebApplication app)
    {
        app.MapGet("/api/incidents/search", async (string? q, string? sortBy, SecureLabDbContext db, CancellationToken ct) =>
        {
            var order = sortBy switch
            {
                null or "" or "createdAtUtc" => "created_at_utc DESC",
                "severity" => "severity", "status" => "status", _ => sortBy
            };
            var sql = "SELECT * FROM incidents WHERE title ILIKE '%" + (q ?? "")
                + "%' OR description ILIKE '%" + (q ?? "") + "%' ORDER BY " + order + " LIMIT 50";
            var rows = await db.Incidents.FromSqlRaw(sql).AsNoTracking().ToListAsync(ct);
            return Results.Ok(rows.Select(row => new
            {
                row.Id, row.Title, row.Description,
                Severity = row.Severity.ToString(), Status = row.Status.ToString(), row.CreatedAtUtc
            }));
        });
        app.MapPost("/api/incidents", CreateIncidentAsync)
            .WithName("CreateIncident")
            .Produces<CreatedIncidentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> CreateIncidentAsync(
        CreateIncidentRequest request, SecureLabDbContext db, CancellationToken ct)
    {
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
            OwnerUserId = DbSeeder.AliceId,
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
