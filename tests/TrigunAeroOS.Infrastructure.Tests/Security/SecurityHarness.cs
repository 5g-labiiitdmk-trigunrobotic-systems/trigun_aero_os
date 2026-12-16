using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Application.Audit;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Users;
using TrigunAeroOS.Infrastructure.Security;
using TrigunAeroOS.Infrastructure.Tests.Persistence;

namespace TrigunAeroOS.Infrastructure.Tests.Security;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

internal sealed class FakeOperatingSystem : IOperatingSystemAdministrator
{
    public bool Elevated { get; set; }

    public bool IsCurrentProcessElevated() => Elevated;
}

/// <summary>
/// One running copy of the application's security services over a real SQLite database.
/// Two desks over the same database behave like two application instances on one PC.
/// </summary>
internal sealed class Desk
{
    public Desk(TestDatabase db, ManualClock clock, IPasswordHasher hasher, FakeOperatingSystem os, AppSettings? appSettings = null)
    {
        var settings = Options.Create(appSettings ?? new AppSettings());
        Session = new SessionContext();
        Authorization = new AuthorizationService(db.UnitOfWork, Session, clock);
        Authentication = new AuthenticationService(db.UnitOfWork, hasher, Session, Authorization, settings, clock);
        Setup = new FirstRunSetupService(db.UnitOfWork, hasher, clock);
        Users = new UserAdministrationService(db.UnitOfWork, Authorization, hasher, clock);
        Audit = new AuditQueryService(db.UnitOfWork, Authorization);
        Recovery = new AdministratorRecoveryService(db.UnitOfWork, hasher, os, clock);
    }

    public SessionContext Session { get; }

    public AuthorizationService Authorization { get; }

    public AuthenticationService Authentication { get; }

    public FirstRunSetupService Setup { get; }

    public UserAdministrationService Users { get; }

    public AuditQueryService Audit { get; }

    public AdministratorRecoveryService Recovery { get; }
}

internal sealed class SecurityHarness : IAsyncDisposable
{
    public const string AdminName = "admin";
    public const string AdminPassword = "admin passphrase 1";

    private SecurityHarness(TestDatabase db)
    {
        Db = db;
        Clock = new ManualClock(TestDatabase.T0);
        Hasher = new Argon2idPasswordHasher(1, 64, 1);
        Os = new FakeOperatingSystem();
        Desk = NewDesk();
    }

    public TestDatabase Db { get; }

    public ManualClock Clock { get; }

    public Argon2idPasswordHasher Hasher { get; }

    public FakeOperatingSystem Os { get; }

    public Desk Desk { get; }

    public static async Task<SecurityHarness> CreateAsync(bool withAdmin = true, string? parentDirectory = null)
    {
        var harness = new SecurityHarness(await TestDatabase.CreateAsync(parentDirectory: parentDirectory));
        if (withAdmin)
        {
            var result = await harness.Desk.Setup.CreateFirstAdministratorAsync(AdminName, "Administrator", AdminPassword, CancellationToken.None);
            Assert.True(result.Succeeded, result.Error);
        }

        return harness;
    }

    public Desk NewDesk(AppSettings? settings = null) => new(Db, Clock, Hasher, Os, settings);

    public async Task SignInAdminAsync() =>
        Assert.True((await Desk.Authentication.SignInAsync(AdminName, AdminPassword, CancellationToken.None)).Succeeded);

    /// <summary>Creates a user as the signed-in administrator, then has them choose their own password.</summary>
    public async Task<(Guid Id, Desk Desk)> CreateReadyUserAsync(string username, Domain.Users.UserRole role, string password)
    {
        var id = await Desk.Users.CreateUserAsync(username, username, role, "temporary password 1", CancellationToken.None);
        var desk = NewDesk();
        Assert.True((await desk.Authentication.SignInAsync(username, "temporary password 1", CancellationToken.None)).MustChangePassword);
        Assert.True((await desk.Authentication.ChangeOwnPasswordAsync("temporary password 1", password, CancellationToken.None)).Succeeded);
        return (id, desk);
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
