namespace TrigunAeroOS.Application.Abstractions.Security;

/// <summary>Result of checking a password against a stored hash.</summary>
public enum PasswordCheck
{
    Mismatch = 0,
    Match = 1,

    /// <summary>The password is right, but the hash uses older parameters and should be replaced.</summary>
    MatchNeedsRehash = 2,
}

/// <summary>Password hashing (SEC-001). Implementations must use a slow, salted, memory-hard algorithm.</summary>
public interface IPasswordHasher
{
    /// <summary>Returns a self-describing encoded hash (algorithm, parameters, salt, hash).</summary>
    string Hash(string password);

    /// <summary>Checks a password in constant time with respect to the hash contents.</summary>
    PasswordCheck Verify(string password, string encodedHash);
}
