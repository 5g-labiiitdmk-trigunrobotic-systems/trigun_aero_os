using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Infrastructure.Security;

namespace TrigunAeroOS.Infrastructure.Tests.Security;

public sealed class Argon2idPasswordHasherTests
{
    // Small parameters keep the suite fast; production parameters are exercised once below.
    private static readonly Argon2idPasswordHasher Fast = new(1, 64, 1);

    [Fact]
    public void Matches_the_RFC_9106_Argon2id_test_vector()
    {
        // RFC 9106 section 5.3: t=3, m=32 KiB, p=4, 32-byte password of 0x01, 16-byte salt of 0x02,
        // 8-byte secret of 0x03, 12-byte associated data of 0x04.
        var tag = Argon2idPasswordHasher.Compute(
            Enumerable.Repeat((byte)0x01, 32).ToArray(),
            Enumerable.Repeat((byte)0x02, 16).ToArray(),
            iterations: 3,
            memoryKiB: 32,
            parallelism: 4,
            length: 32,
            secret: Enumerable.Repeat((byte)0x03, 8).ToArray(),
            associatedData: Enumerable.Repeat((byte)0x04, 12).ToArray());

        Assert.Equal("0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659", Convert.ToHexStringLower(tag));
    }

    [Fact]
    public void Production_parameters_produce_a_verifiable_PHC_string()
    {
        var hasher = new Argon2idPasswordHasher();
        var hash = hasher.Hash("correct horse battery");
        Assert.StartsWith("$argon2id$v=19$m=65536,t=3,p=2$", hash, StringComparison.Ordinal);
        Assert.Equal(PasswordCheck.Match, hasher.Verify("correct horse battery", hash));
    }

    [Fact]
    public void Same_password_gets_a_different_salt_each_time()
    {
        var a = Fast.Hash("correct horse battery");
        var b = Fast.Hash("correct horse battery");
        Assert.NotEqual(a, b);
        Assert.Equal(PasswordCheck.Match, Fast.Verify("correct horse battery", a));
        Assert.Equal(PasswordCheck.Match, Fast.Verify("correct horse battery", b));
    }

    [Theory]
    [InlineData("Correct horse battery")]
    [InlineData("correct horse battery ")]
    [InlineData("")]
    public void Wrong_password_does_not_match(string attempt) =>
        Assert.Equal(PasswordCheck.Mismatch, Fast.Verify(attempt, Fast.Hash("correct horse battery")));

    [Fact]
    public void Hash_does_not_contain_the_password()
    {
        var hash = Fast.Hash("correct horse battery");
        Assert.DoesNotContain("horse", hash, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Older_parameters_still_verify_and_ask_for_a_rehash()
    {
        var old = new Argon2idPasswordHasher(2, 64, 1).Hash("correct horse battery");
        Assert.Equal(PasswordCheck.MatchNeedsRehash, Fast.Verify("correct horse battery", old));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("$argon2i$v=19$m=64,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=16$m=64,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=64,t=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=64,t=1,p=1$***$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=99999999,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=64,t=1000,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=64,t=-1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA")]
    public void Malformed_or_abusive_hashes_are_refused_without_hashing(string encoded) =>
        Assert.Equal(PasswordCheck.Mismatch, Fast.Verify("anything at all", encoded));

    [Fact]
    public void Tampered_hash_does_not_match()
    {
        // Change a character well inside the tag. The last base64 character of a 32-byte tag
        // carries two padding bits, so changing it alone can leave the decoded bytes the same.
        var hash = Fast.Hash("correct horse battery");
        var i = hash.Length - 10;
        var swapped = hash[i] == 'A' ? 'B' : 'A';
        Assert.Equal(PasswordCheck.Mismatch, Fast.Verify("correct horse battery", hash[..i] + swapped + hash[(i + 1)..]));
    }

    [Fact]
    public void Empty_password_cannot_be_hashed() =>
        Assert.Throws<ArgumentException>(() => Fast.Hash(string.Empty));
}
