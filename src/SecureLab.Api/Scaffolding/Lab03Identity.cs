using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SecureLab.Api.Data;
using SecureLab.Api.Data.Entities;

namespace SecureLab.Api.Scaffolding;

public static class Lab03Identity
{
    public static void AddLab03Identity(this WebApplicationBuilder builder)
    {
        builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 10;
        }).AddEntityFrameworkStores<SecureLabDbContext>().AddDefaultTokenProviders();
        builder.Services.AddAuthorization();
        builder.AddLoginRateLimit();
        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
    }

    public static void MapLab03Identity(this WebApplication app)
    {
        app.MapPost("/api/auth/register", RegisterAsync)
            .Produces<RegisteredUserResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/api/auth/login", LoginAsync)
            .RequireRateLimiting(LoginRateLimit.PolicyName)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        app.MapPost("/api/auth/logout", LogoutAsync).RequireAuthorization();
        app.MapGet("/api/me", GetCurrentUserAsync)
            .RequireAuthorization()
            .Produces<CurrentUserResponse>();
        // Приклад лише mechanics: не повертає identity і не реалізує оцінювану operation.
        app.MapGet("/api/auth/session-check", () => Results.NoContent()).RequireAuthorization();
    }

    private static async Task<IResult> RegisterAsync(
        RegistrationInput input, UserManager<ApplicationUser> users, HttpContext httpContext)
    {
        // Only fields named by the contract are normalized; the password is passed to Identity unchanged.
        var userName = input.UserName?.Trim() ?? "";
        var email = input.Email?.Trim() ?? "";
        var displayName = input.DisplayName?.Trim() ?? "";

        var errors = RegistrationRules.Validate(userName, email, displayName, input.Password);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // Id and role are assigned only by the server; PasswordHash is produced by Identity.
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(), UserName = userName, Email = email, DisplayName = displayName
        };
        IdentityResult result;
        try
        {
            result = await users.CreateAsync(user, input.Password!);
        }
        catch (DbUpdateException error)
            when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two parallel requests with one user name: the unique index rejects the second one.
            AuthEvents.Write(httpContext, "register", "conflict");
            return RegistrationConflict();
        }

        if (!result.Succeeded)
        {
            var codes = result.Errors.Select(item => item.Code).ToArray();
            if (codes.Any(code => code is "DuplicateUserName" or "DuplicateEmail"))
            {
                AuthEvents.Write(httpContext, "register", "conflict");
                return RegistrationConflict();
            }

            AuthEvents.Write(httpContext, "register", "rejected");
            return codes.Any(code => code.StartsWith("Password", StringComparison.Ordinal))
                ? Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["password"] = ["Щонайменше 10 символів: велика й мала літери, цифра та інший символ."]
                })
                : RegistrationFailed();
        }

        var role = await users.AddToRoleAsync(user, DbSeeder.ReporterRole);
        if (!role.Succeeded)
        {
            throw new InvalidOperationException("Default role assignment failed.");
        }

        AuthEvents.Write(httpContext, "register", "succeeded", user.Id);
        return Results.Created("/api/me", new RegisteredUserResponse(user.Id, userName, displayName));
    }

    private static IResult RegistrationFailed() => Results.Problem(
        title: "Реєстрацію не виконано",
        detail: "Перевірте введені дані та вимоги до пароля.",
        statusCode: StatusCodes.Status400BadRequest);

    // One body for a taken user name and a taken email: the response does not say which one exists.
    private static IResult RegistrationConflict() => Results.Problem(
        title: "Реєстрацію не виконано",
        detail: "Обліковий запис з такими даними створити неможливо.",
        statusCode: StatusCodes.Status409Conflict);

    private static async Task<IResult> LoginAsync(
        LoginInput input, SignInManager<ApplicationUser> signIn, HttpContext httpContext)
    {
        // Every rejected login has the same external result, so it does not reveal whether the account exists.
        if (string.IsNullOrWhiteSpace(input.UserName) || input.UserName.Length > RegistrationRules.EmailMaxLength
            || string.IsNullOrEmpty(input.Password) || input.Password.Length > RegistrationRules.PasswordMaxLength)
        {
            AuthEvents.Write(httpContext, "login", "failed");
            return Results.Unauthorized();
        }

        var result = await signIn.PasswordSignInAsync(input.UserName, input.Password, false, false);
        if (!result.Succeeded)
        {
            // The typed user name is not logged: people sometimes type a password into this field.
            AuthEvents.Write(httpContext, "login", "failed");
            return Results.Unauthorized();
        }

        var user = await signIn.UserManager.FindByNameAsync(input.UserName);
        AuthEvents.Write(httpContext, "login", "succeeded", user?.Id);
        return Results.NoContent();
    }

    private static async Task<IResult> LogoutAsync(
        ClaimsPrincipal principal, SignInManager<ApplicationUser> signIn, HttpContext httpContext)
    {
        Guid? subjectId = principal.TryGetUserId(out var userId) ? userId : null;
        await signIn.SignOutAsync();
        AuthEvents.Write(httpContext, "logout", "succeeded", subjectId);
        return Results.NoContent();
    }

    private static async Task<IResult> GetCurrentUserAsync(
        ClaimsPrincipal principal, SecureLabDbContext db, CancellationToken ct)
    {
        // The only source of identity is the principal built by the cookie authentication handler.
        if (!principal.TryGetUserId(out var userId))
        {
            return Results.Unauthorized();
        }

        var profile = await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new CurrentUserResponse(user.Id, user.UserName!, user.DisplayName))
            .SingleOrDefaultAsync(ct);
        return profile is null ? Results.Unauthorized() : Results.Ok(profile);
    }
}

public sealed record RegistrationInput(string? UserName, string? Email, string? DisplayName, string? Password);
public sealed record LoginInput(string? UserName, string? Password);
public sealed record RegisteredUserResponse(Guid Id, string UserName, string DisplayName);
public sealed record CurrentUserResponse(Guid UserId, string UserName, string DisplayName);
