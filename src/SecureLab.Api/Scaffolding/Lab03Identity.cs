using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
            .ProducesValidationProblem();
        app.MapPost("/api/auth/login", LoginAsync);
        app.MapPost("/api/auth/logout", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
        app.MapGet("/api/me", GetCurrentUserAsync)
            .RequireAuthorization()
            .Produces<CurrentUserResponse>();
        // Приклад лише mechanics: не повертає identity і не реалізує оцінювану operation.
        app.MapGet("/api/auth/session-check", () => Results.NoContent()).RequireAuthorization();
    }

    private static async Task<IResult> RegisterAsync(RegistrationInput input, UserManager<ApplicationUser> users)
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
        var result = await users.CreateAsync(user, input.Password!);
        if (!result.Succeeded)
        {
            return RegistrationFailed();
        }

        var role = await users.AddToRoleAsync(user, DbSeeder.ReporterRole);
        if (!role.Succeeded)
        {
            throw new InvalidOperationException("Default role assignment failed.");
        }

        return Results.Created("/api/me", new RegisteredUserResponse(user.Id, userName, displayName));
    }

    private static IResult RegistrationFailed() => Results.Problem(
        title: "Реєстрацію не виконано",
        detail: "Перевірте введені дані та вимоги до пароля.",
        statusCode: StatusCodes.Status400BadRequest);

    private static async Task<IResult> LoginAsync(LoginInput input, SignInManager<ApplicationUser> signIn)
    {
        // Every rejected login has the same external result, so it does not reveal whether the account exists.
        if (string.IsNullOrWhiteSpace(input.UserName) || input.UserName.Length > RegistrationRules.EmailMaxLength
            || string.IsNullOrEmpty(input.Password) || input.Password.Length > RegistrationRules.PasswordMaxLength)
        {
            return Results.Unauthorized();
        }

        var result = await signIn.PasswordSignInAsync(input.UserName, input.Password, false, false);
        return result.Succeeded ? Results.NoContent() : Results.Unauthorized();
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
