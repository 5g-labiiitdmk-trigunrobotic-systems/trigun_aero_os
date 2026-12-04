using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Users;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class UserTests
{
    [Fact]
    public void Create_trims_and_starts_active()
    {
        var user = User.Create(Guid.NewGuid(), "  pilot.one ", " Pilot One ", UserRole.Operator, T0);

        Assert.Equal("pilot.one", user.Username);
        Assert.Equal("Pilot One", user.DisplayName);
        Assert.True(user.IsActive);
        Assert.Equal(T0, user.CreatedAtUtc);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("-leadingdash")]
    [InlineData("semi;colon")]
    public void Rejects_bad_usernames(string username)
    {
        Assert.Throws<DomainValidationException>(() => User.Create(Guid.NewGuid(), username, "Name", UserRole.Viewer, T0));
    }

    [Fact]
    public void Rejects_overlong_username()
    {
        Assert.Throws<DomainValidationException>(() => User.Create(Guid.NewGuid(), new string('a', 65), "Name", UserRole.Viewer, T0));
    }

    [Fact]
    public void Rejects_empty_id_unknown_role_and_non_utc_time()
    {
        Assert.Throws<DomainValidationException>(() => User.Create(Guid.Empty, "a", "A", UserRole.Viewer, T0));
        Assert.Throws<DomainValidationException>(() => User.Create(Guid.NewGuid(), "a", "A", (UserRole)99, T0));
        Assert.Throws<DomainValidationException>(() => User.Create(Guid.NewGuid(), "a", "A", UserRole.Viewer, T0.ToOffset(TimeSpan.FromHours(5.5))));
    }

    [Fact]
    public void Deactivate_and_reactivate_update_timestamp()
    {
        var user = User.Create(Guid.NewGuid(), "a", "A", UserRole.Viewer, T0);

        user.Deactivate(T0.AddMinutes(1));
        Assert.False(user.IsActive);
        Assert.Equal(T0.AddMinutes(1), user.UpdatedAtUtc);

        user.Reactivate(T0.AddMinutes(2));
        Assert.True(user.IsActive);
    }

    [Fact]
    public void Rejects_control_characters_in_display_name()
    {
        Assert.Throws<DomainValidationException>(() => User.Create(Guid.NewGuid(), "a", "bad\nname", UserRole.Viewer, T0));
    }
}
