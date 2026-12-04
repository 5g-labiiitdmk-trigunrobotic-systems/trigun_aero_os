using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Security;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>The session is kept but hidden until the same user enters their password again.</summary>
public sealed partial class LockViewModel(ShellViewModel shell, AuthenticationService authentication, ISessionContext session, ILogger logger)
    : PageViewModel(shell, logger)
{
    public string LockedFor { get; } = session.Current is { } p ? $"Locked. Signed in as {p.DisplayName} ({p.Username})." : "Locked.";

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [RelayCommand]
    private Task UnlockAsync() => RunAsync(async () =>
    {
        var result = await authentication.UnlockAsync(Password, CancellationToken.None).ConfigureAwait(true);
        Password = string.Empty;
        switch (result.Outcome)
        {
            case SignInOutcome.Succeeded when result.MustChangePassword:
                Shell.ShowChangePassword(required: true);
                break;
            case SignInOutcome.Succeeded:
                Shell.ShowHome();
                break;
            case SignInOutcome.LockedOut:
                Message = SignInViewModel.DescribeLockout(result.LockedUntilUtc);
                break;
            case SignInOutcome.AccountDisabled:
                Shell.ShowSignIn("This account has been deactivated. Ask an administrator.");
                break;
            default:
                if (session.Current is null)
                {
                    Shell.ShowSignIn("Your session has ended. Please sign in again.");
                }
                else
                {
                    Message = "The password is incorrect.";
                }

                break;
        }
    });

    [RelayCommand]
    private Task SignOutAsync() => Shell.SignOutAsync();
}
