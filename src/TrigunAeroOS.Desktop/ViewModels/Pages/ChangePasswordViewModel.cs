using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Security;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Changes the signed-in user's password. When required, the only other way out is signing out.</summary>
public sealed partial class ChangePasswordViewModel(ShellViewModel shell, AuthenticationService authentication, ILogger logger, bool isRequired)
    : PageViewModel(shell, logger)
{
    public bool IsRequired { get; } = isRequired;

    public bool IsOptional => !IsRequired;

    public string Heading => IsRequired
        ? "Your password was set by an administrator. Choose your own password to continue."
        : "Change your password";

    [ObservableProperty]
    public partial string CurrentPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPassword { get; set; } = string.Empty;

    [RelayCommand]
    private Task ChangeAsync() => RunAsync(async () =>
    {
        if (!string.Equals(NewPassword, ConfirmPassword, StringComparison.Ordinal))
        {
            Message = "The two new passwords do not match.";
            return;
        }

        var result = await authentication.ChangeOwnPasswordAsync(CurrentPassword, NewPassword, CancellationToken.None).ConfigureAwait(true);
        CurrentPassword = NewPassword = ConfirmPassword = string.Empty;
        if (result.Succeeded)
        {
            Shell.ShowHome("Password changed.");
        }
        else
        {
            Message = result.Error;
        }
    });

    [RelayCommand]
    private void Cancel()
    {
        if (!IsRequired)
        {
            Shell.ShowHome();
        }
    }

    [RelayCommand]
    private Task SignOutAsync() => Shell.SignOutAsync();
}
