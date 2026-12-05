namespace TrigunAeroOS.Domain.Security;

/// <summary>
/// Password rules following NIST SP 800-63B: a minimum length, a generous maximum, no composition
/// rules, and no password equal to the username. Returns a reason instead of throwing so the
/// UI can show it; the reason never contains the password.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    public static string? Check(string? password, string username)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            return $"Password must be at least {MinLength} characters.";
        }

        if (password.Length > MaxLength)
        {
            return $"Password must be at most {MaxLength} characters.";
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            return "Password must not be only spaces.";
        }

        if (string.Equals(password.Trim(), username?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return "Password must not be the same as the username.";
        }

        return null;
    }
}
