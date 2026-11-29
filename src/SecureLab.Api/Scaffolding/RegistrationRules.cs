using System.Net.Mail;
using System.Text.RegularExpressions;

namespace SecureLab.Api.Scaffolding;

// Contract of POST /api/auth/register. Password complexity is checked by the Identity password policy.
public static class RegistrationRules
{
    public const int EmailMaxLength = 256;
    public const int DisplayNameMinLength = 2;
    public const int DisplayNameMaxLength = 120;
    public const int PasswordMaxLength = 128;

    private static readonly Regex UserNamePattern = new(@"\A[A-Za-z0-9._-]{3,32}\z");

    public static Dictionary<string, string[]> Validate(
        string userName, string email, string displayName, string? password)
    {
        var errors = new Dictionary<string, string[]>();

        if (!UserNamePattern.IsMatch(userName))
        {
            errors["userName"] = ["Від 3 до 32 символів: латинські літери, цифри, крапка, дефіс або підкреслення."];
        }

        if (email.Length > EmailMaxLength || !MailAddress.TryCreate(email, out var address)
            || address.Address != email || !address.Host.Contains('.'))
        {
            errors["email"] = ["Потрібна коректна адреса довжиною до 256 символів."];
        }

        if (displayName.Length is < DisplayNameMinLength or > DisplayNameMaxLength
            || displayName.Any(char.IsControl))
        {
            errors["displayName"] = ["Від 2 до 120 символів без керівних символів."];
        }

        if (string.IsNullOrEmpty(password) || password.Length > PasswordMaxLength)
        {
            errors["password"] = ["Поле password є обов'язковим і має бути не довшим за 128 символів."];
        }

        return errors;
    }
}
