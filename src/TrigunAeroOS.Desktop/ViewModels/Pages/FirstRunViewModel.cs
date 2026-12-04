using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Security;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Shown only while the database has no users: creates the first administrator (no default account exists).</summary>
public sealed partial class FirstRunViewModel(ShellViewModel shell, FirstRunSetupService setup, ILogger logger) : PageViewModel(shell, logger)
{
    [ObservableProperty]
    public partial string Username { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPassword { get; set; } = string.Empty;

    [RelayCommand]
    private Task CreateAsync() => RunAsync(async () =>
    {
        if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
        {
            Message = "The two passwords do not match.";
            return;
        }

        var result = await setup.CreateFirstAdministratorAsync(Username, DisplayName, Password, CancellationToken.None).ConfigureAwait(true);
        Password = ConfirmPassword = string.Empty;
        if (result.Succeeded)
        {
            Shell.ShowSignIn("Administrator account created. Sign in to continue.");
        }
        else
        {
            Message = result.Error;
        }
    });
}
