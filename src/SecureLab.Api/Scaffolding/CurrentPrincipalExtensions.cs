using System.Security.Claims;

namespace SecureLab.Api.Scaffolding;

public static class CurrentPrincipalExtensions
{
    // Reads the identifier only from claims of an authenticated principal.
    public static bool TryGetUserId(this ClaimsPrincipal principal, out Guid userId)
    {
        userId = Guid.Empty;
        return principal.Identity?.IsAuthenticated == true
            && Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out userId);
    }
}
