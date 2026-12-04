using System.Text.RegularExpressions;
using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Users;

/// <summary>
/// A local user account (IAM-001, IAM-004). Credentials are not part of this entity yet;
/// password hashing (Argon2id) and sign-in arrive in Phase 3.
/// </summary>
public sealed partial class User
{
    public const int MaxUsernameLength = 64;
    public const int MaxDisplayNameLength = 128;

    private User(Guid id, string username, string displayName, UserRole role, bool isActive, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc)
    {
        Id = id;
        Username = username;
        DisplayName = displayName;
        Role = role;
        IsActive = isActive;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; }

    /// <summary>Unique, case-insensitive sign-in name.</summary>
    public string Username { get; }

    public string DisplayName { get; private set; }

    public UserRole Role { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    public static User Create(Guid id, string username, string displayName, UserRole role, DateTimeOffset nowUtc)
    {
        Guard.Utc(nowUtc, nameof(nowUtc));
        return new User(
            Guard.NotEmpty(id, nameof(Id)),
            ValidateUsername(username),
            Guard.RequiredText(displayName, MaxDisplayNameLength, nameof(DisplayName)),
            ValidateRole(role),
            isActive: true,
            nowUtc,
            nowUtc);
    }

    /// <summary>Rebuilds a stored user. Invariants are re-checked so corrupt rows are rejected, not trusted.</summary>
    public static User Rehydrate(Guid id, string username, string displayName, UserRole role, bool isActive, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc) =>
        new(
            Guard.NotEmpty(id, nameof(Id)),
            ValidateUsername(username),
            Guard.RequiredText(displayName, MaxDisplayNameLength, nameof(DisplayName)),
            ValidateRole(role),
            isActive,
            Guard.Utc(createdAtUtc, nameof(CreatedAtUtc)),
            Guard.Utc(updatedAtUtc, nameof(UpdatedAtUtc)));

    public void ChangeDisplayName(string displayName, DateTimeOffset nowUtc)
    {
        DisplayName = Guard.RequiredText(displayName, MaxDisplayNameLength, nameof(DisplayName));
        Touch(nowUtc);
    }

    public void ChangeRole(UserRole role, DateTimeOffset nowUtc)
    {
        Role = ValidateRole(role);
        Touch(nowUtc);
    }

    public void Deactivate(DateTimeOffset nowUtc)
    {
        IsActive = false;
        Touch(nowUtc);
    }

    public void Reactivate(DateTimeOffset nowUtc)
    {
        IsActive = true;
        Touch(nowUtc);
    }

    private void Touch(DateTimeOffset nowUtc) => UpdatedAtUtc = Guard.Utc(nowUtc, nameof(nowUtc));

    private static string ValidateUsername(string username)
    {
        var value = Guard.RequiredText(username, MaxUsernameLength, nameof(Username));
        return UsernamePattern().IsMatch(value)
            ? value
            : throw new DomainValidationException("Username may contain only letters, digits, '.', '_' and '-', and must start with a letter or digit.");
    }

    private static UserRole ValidateRole(UserRole role)
    {
        Guard.Defined(role, nameof(Role));
        return role;
    }
}
