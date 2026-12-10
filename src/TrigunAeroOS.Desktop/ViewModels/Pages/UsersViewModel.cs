using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Users;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>
/// Minimal user administration (IAM-002..005). Every rule (permission, last administrator,
/// no self-demotion) is enforced by <see cref="UserAdministrationService"/>; this page only collects input.
/// </summary>
public sealed partial class UsersViewModel(ShellViewModel shell, UserAdministrationService users, ILogger logger) : PageViewModel(shell, logger)
{
    public ObservableCollection<User> Users { get; } = [];

    public IReadOnlyList<UserRole> Roles { get; } = Enum.GetValues<UserRole>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial User? SelectedUser { get; set; }

    public bool HasSelection => SelectedUser is not null;

    [ObservableProperty]
    public partial UserRole SelectedRole { get; set; } = UserRole.Viewer;

    [ObservableProperty]
    public partial string NewUsername { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewDisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial UserRole NewRole { get; set; } = UserRole.Viewer;

    [ObservableProperty]
    public partial string TemporaryPassword { get; set; } = string.Empty;

    public override Task LoadAsync() => RunAsync(ReloadAsync);

    partial void OnSelectedUserChanged(User? value)
    {
        if (value is not null)
        {
            SelectedRole = value.Role;
        }
    }

    [RelayCommand]
    private Task CreateAsync() => RunAsync(async () =>
    {
        await users.CreateUserAsync(NewUsername, NewDisplayName, NewRole, TemporaryPassword, CancellationToken.None).ConfigureAwait(true);
        var created = NewUsername.Trim();
        NewUsername = NewDisplayName = TemporaryPassword = string.Empty;
        await ReloadAsync().ConfigureAwait(true);
        Message = $"Created {created}. They must choose a new password at first sign-in.";
    });

    [RelayCommand]
    private Task ApplyRoleAsync() => ForSelectedAsync(async user =>
    {
        await users.ChangeRoleAsync(user.Id, SelectedRole, CancellationToken.None).ConfigureAwait(true);
        return $"{user.Username} is now {SelectedRole}.";
    });

    [RelayCommand]
    private Task DeactivateAsync() => ForSelectedAsync(async user =>
    {
        await users.DeactivateAsync(user.Id, CancellationToken.None).ConfigureAwait(true);
        return $"{user.Username} is deactivated and signed out.";
    });

    [RelayCommand]
    private Task ReactivateAsync() => ForSelectedAsync(async user =>
    {
        await users.ReactivateAsync(user.Id, CancellationToken.None).ConfigureAwait(true);
        return $"{user.Username} is active again.";
    });

    [RelayCommand]
    private Task ResetPasswordAsync() => ForSelectedAsync(async user =>
    {
        await users.ResetPasswordAsync(user.Id, TemporaryPassword, CancellationToken.None).ConfigureAwait(true);
        TemporaryPassword = string.Empty;
        return $"Password reset for {user.Username}. They must change it at next sign-in.";
    });

    [RelayCommand]
    private void Back() => _ = Shell.NavigateAsync(Section.SystemSettings);

    private Task ForSelectedAsync(Func<User, Task<string>> action) => RunAsync(async () =>
    {
        if (SelectedUser is not { } user)
        {
            Message = "Select a user first.";
            return;
        }

        var done = await action(user).ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
        Message = done;
    });

    private async Task ReloadAsync()
    {
        var selectedId = SelectedUser?.Id;
        var list = await users.ListAsync(PageRequest.First(PageRequest.MaxPageSize), CancellationToken.None).ConfigureAwait(true);
        Users.Clear();
        foreach (var user in list)
        {
            Users.Add(user);
        }

        SelectedUser = Users.FirstOrDefault(u => u.Id == selectedId);
    }
}
