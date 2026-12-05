using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class AuditEventTests
{
    [Theory]
    [InlineData("mission.archived")]
    [InlineData("flight_session.interrupted")]
    [InlineData("user.role.changed")]
    public void Accepts_dotted_lower_case_codes(string type)
    {
        var e = AuditEvent.Create(Guid.NewGuid(), null, type, "mission", "abc", T0);

        Assert.Equal(type, e.EventType);
    }

    [Theory]
    [InlineData("Mission.Archived")]
    [InlineData("nodot")]
    [InlineData("has space.x")]
    [InlineData(".leading")]
    public void Rejects_bad_codes(string type)
    {
        Assert.Throws<DomainValidationException>(() => AuditEvent.Create(Guid.NewGuid(), null, type, null, null, T0));
    }

    [Fact]
    public void Rejects_oversized_details_and_empty_user_id()
    {
        Assert.Throws<DomainValidationException>(() =>
            AuditEvent.Create(Guid.NewGuid(), null, "a.b", null, null, T0, "\"" + new string('x', AuditEvent.MaxDetailsLength) + "\""));
        Assert.Throws<DomainValidationException>(() => AuditEvent.Create(Guid.NewGuid(), Guid.Empty, "a.b", null, null, T0));
    }

    [Fact]
    public void Rejects_details_that_are_not_a_json_object()
    {
        Assert.Throws<DomainValidationException>(() => AuditEvent.Create(Guid.NewGuid(), null, "a.b", null, null, T0, "not json"));
        Assert.Throws<DomainValidationException>(() => AuditEvent.Create(Guid.NewGuid(), null, "a.b", null, null, T0, "[1,2]"));

        var ok = AuditEvent.Create(Guid.NewGuid(), null, "a.b", null, null, T0, """{"count":3}""");
        Assert.Equal("""{"count":3}""", ok.DetailsJson);
    }
}
