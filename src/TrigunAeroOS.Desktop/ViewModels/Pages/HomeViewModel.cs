using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Signed-in landing page: who is signed in and what their role allows. No vehicle or flight commands.</summary>
public sealed partial class HomeViewModel : PageViewModel
{
    private readonly AuthenticationService _authentication;

    public HomeViewModel(ShellViewModel shell, AuthenticationService authentication, SessionPrincipal principal, ILogger logger, string? message)
        : base(shell, logger)
    {
        ArgumentNullException.ThrowIfNull(principal);
        _authentication = authentication;
        SignedInAs = $"Signed in as {principal.DisplayName} ({principal.Username}), role: {principal.Role}";
        Permissions = [.. RolePermissions.For(principal.Role).Order().Select(p => p.ToString())];
        CanManageUsers = principal.Role == UserRole.Administrator;
        Message = message;
    }

    public string SignedInAs { get; }

    /// <summary>Shown so testers can see the role matrix in effect. Every action is still checked again in the service layer.</summary>
    public IReadOnlyList<string> Permissions { get; }

    /// <summary>Only hides the button; the user administration service checks the permission itself.</summary>
    public bool CanManageUsers { get; }

    [RelayCommand]
    private Task LockAsync() => RunAsync(async () =>
    {
        await _authentication.LockAsync(CancellationToken.None).ConfigureAwait(true);
        Shell.ShowLock();
    });

    [RelayCommand]
    private Task SignOutAsync() => Shell.SignOutAsync();

    [RelayCommand]
    private void ChangePassword() => Shell.ShowChangePassword(required: false);

    [RelayCommand]
    private Task ManageUsersAsync() => Shell.ShowUsersAsync();
}
