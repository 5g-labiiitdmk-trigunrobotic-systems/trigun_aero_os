using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Security;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

public sealed partial class SignInViewModel : PageViewModel
{
    private readonly AuthenticationService _authentication;

    public SignInViewModel(ShellViewModel shell, AuthenticationService authentication, ILogger logger, string? message)
        : base(shell, logger)
    {
        _authentication = authentication;
        Message = message;
    }

    [ObservableProperty]
    public partial string Username { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [RelayCommand]
    private Task SignInAsync() => RunAsync(async () =>
    {
        var result = await _authentication.SignInAsync(Username, Password, CancellationToken.None).ConfigureAwait(true);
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
                Message = DescribeLockout(result.LockedUntilUtc);
                break;
            case SignInOutcome.AccountDisabled:
                Message = "This account has been deactivated. Ask an administrator.";
                break;
            default:
                Message = "The username or password is incorrect.";
                break;
        }
    });

    internal static string DescribeLockout(DateTimeOffset? lockedUntilUtc) =>
        lockedUntilUtc is { } until
            ? string.Create(CultureInfo.CurrentCulture, $"Too many failed attempts. Try again after {until.ToLocalTime():t}.")
            : "Too many failed attempts. Try again later.";
}
