using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using TrigunAeroOS.Application.Abstractions.Security;

namespace TrigunAeroOS.Infrastructure.Security;

/// <summary>
/// Argon2id password hashing (SEC-001, OWASP Password Storage Cheat Sheet), stored as a PHC string:
/// <c>$argon2id$v=19$m=65536,t=3,p=2$&lt;salt&gt;$&lt;hash&gt;</c> with unpadded standard Base64.
/// Parameters are fixed in code rather than configuration so a mistaken setting cannot weaken
/// every new hash. Stored hashes with other parameters still verify and are flagged for rehash.
/// </summary>
internal sealed class Argon2idPasswordHasher : IPasswordHasher
{
    public const int DefaultIterations = 3;
    public const int DefaultMemoryKiB = 64 * 1024;
    public const int DefaultParallelism = 2;

    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const int Version = 19;

    // Upper bounds when reading a stored hash, so a tampered row cannot make verification
    // allocate gigabytes or spin for minutes.
    private const int MaxIterations = 16;
    private const int MaxMemoryKiB = 1024 * 1024;
    private const int MaxParallelism = 16;

    /// <summary>Longest password accepted for hashing; the password policy allows at most 128 characters.</summary>
    private const int MaxPasswordChars = 1024;

    private readonly int _iterations;
    private readonly int _memoryKiB;
    private readonly int _parallelism;

    public Argon2idPasswordHasher()
        : this(DefaultIterations, DefaultMemoryKiB, DefaultParallelism)
    {
    }

    /// <summary>Lets tests use small parameters so the suite stays fast.</summary>
    internal Argon2idPasswordHasher(int iterations, int memoryKiB, int parallelism)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(parallelism, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryKiB, 8 * parallelism);
        _iterations = iterations;
        _memoryKiB = memoryKiB;
        _parallelism = parallelism;
    }

    public string Hash(string password)
    {
        ValidatePassword(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Compute(password, salt, _iterations, _memoryKiB, _parallelism, HashBytes);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"$argon2id$v={Version}$m={_memoryKiB},t={_iterations},p={_parallelism}${ToB64(salt)}${ToB64(hash)}");
    }

    public PasswordCheck Verify(string password, string encodedHash)
    {
        ArgumentNullException.ThrowIfNull(password);
        // An empty password can never have been hashed (Hash refuses it), so it cannot match.
        if (password.Length == 0 || password.Length > MaxPasswordChars || !TryParse(encodedHash, out var parsed))
        {
            return PasswordCheck.Mismatch;
        }

        var actual = Compute(password, parsed.Salt, parsed.Iterations, parsed.MemoryKiB, parsed.Parallelism, parsed.Hash.Length);
        if (!CryptographicOperations.FixedTimeEquals(actual, parsed.Hash))
        {
            return PasswordCheck.Mismatch;
        }

        var current = parsed.Iterations == _iterations && parsed.MemoryKiB == _memoryKiB && parsed.Parallelism == _parallelism
            && parsed.Salt.Length == SaltBytes && parsed.Hash.Length == HashBytes;
        return current ? PasswordCheck.Match : PasswordCheck.MatchNeedsRehash;
    }

    internal static byte[] Compute(string password, byte[] salt, int iterations, int memoryKiB, int parallelism, int length) =>
        Compute(Encoding.UTF8.GetBytes(password), salt, iterations, memoryKiB, parallelism, length, secret: null, associatedData: null);

    internal static byte[] Compute(byte[] password, byte[] salt, int iterations, int memoryKiB, int parallelism, int length, byte[]? secret, byte[]? associatedData)
    {
        using var argon = new Argon2id(password)
        {
            Salt = salt,
            Iterations = iterations,
            MemorySize = memoryKiB,
            DegreeOfParallelism = parallelism,
            KnownSecret = secret,
            AssociatedData = associatedData,
        };
        try
        {
            return argon.GetBytes(length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    private static void ValidatePassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length == 0 || password.Length > MaxPasswordChars)
        {
            throw new ArgumentException("Password length is outside the accepted range.", nameof(password));
        }
    }

    private static bool TryParse(string? encoded, out ParsedHash parsed)
    {
        parsed = default;
        if (string.IsNullOrEmpty(encoded) || encoded.Length > 512)
        {
            return false;
        }

        // "", "argon2id", "v=19", "m=..,t=..,p=..", salt, hash
        var parts = encoded.Split('$');
        if (parts.Length != 6 || parts[0].Length != 0 || parts[1] != "argon2id" || parts[2] != "v=19")
        {
            return false;
        }

        var settings = parts[3].Split(',');
        if (settings.Length != 3
            || !TryReadSetting(settings[0], "m=", out var memory)
            || !TryReadSetting(settings[1], "t=", out var iterations)
            || !TryReadSetting(settings[2], "p=", out var parallelism))
        {
            return false;
        }

        if (iterations is < 1 or > MaxIterations || parallelism is < 1 or > MaxParallelism || memory < 8 * parallelism || memory > MaxMemoryKiB)
        {
            return false;
        }

        if (!TryFromB64(parts[4], out var salt) || !TryFromB64(parts[5], out var hash) || salt.Length < 8 || salt.Length > 64 || hash.Length < 16 || hash.Length > 64)
        {
            return false;
        }

        parsed = new ParsedHash(iterations, memory, parallelism, salt, hash);
        return true;
    }

    private static bool TryReadSetting(string text, string prefix, out int value)
    {
        value = 0;
        return text.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string ToB64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private static bool TryFromB64(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length == 0 || text.Contains('=', StringComparison.Ordinal))
        {
            return false;
        }

        var padded = text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '=');
        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private readonly record struct ParsedHash(int Iterations, int MemoryKiB, int Parallelism, byte[] Salt, byte[] Hash);
}
