using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Application.Security;

/// <summary>Who is signed in on this desktop. A snapshot taken at sign-in; authorization re-reads the database.</summary>
public sealed record SessionPrincipal(Guid SessionId, Guid UserId, string Username, string DisplayName, UserRole Role);

/// <summary>Holds the current session for this application instance.</summary>
public interface ISessionContext
{
    SessionPrincipal? Current { get; }

    event EventHandler? Changed;
}

/// <summary>Thread-safe in-memory holder. Only the authentication services change it.</summary>
public sealed class SessionContext : ISessionContext
{
    private readonly Lock _gate = new();
    private SessionPrincipal? _current;

    public event EventHandler? Changed;

    public SessionPrincipal? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    internal void Set(SessionPrincipal? principal)
    {
        lock (_gate)
        {
            _current = principal;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
