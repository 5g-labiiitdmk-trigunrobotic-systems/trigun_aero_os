using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Common state for the shell's pages: a busy flag and one message line.</summary>
public abstract partial class PageViewModel(ShellViewModel shell, ILogger logger) : ObservableObject
{
    protected ShellViewModel Shell { get; } = shell;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Loads the page's data. Runs after the page is shown, so the window never waits on it.</summary>
    public virtual Task LoadAsync() => Task.CompletedTask;

    /// <summary>The application services, reached through the shell.</summary>
    protected DesktopServices Services => Shell.Services;

    /// <summary>The map background, shared by every map (ADR-0018).</summary>
    public MapBasemap Basemap => Shell.Basemap;

    protected static CancellationToken None => CancellationToken.None;

    [ObservableProperty]
    public partial string? Message { get; set; }

    private Func<Task>? _pending;

    /// <summary>
    /// For work that follows a selection: if the page is busy (often because the selection was
    /// set by the work in progress, such as picking the first item after loading), it runs as
    /// soon as that work finishes instead of being skipped. Only the latest request is kept.
    /// Before Phase 7 such work was silently skipped (defect D-4).
    /// </summary>
    protected Task RunWhenFreeAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsBusy)
        {
            _pending = action;
            return Task.CompletedTask;
        }

        return RunAsync(action);
    }

    /// <summary>
    /// Runs an action, turning expected failures into a message. A refused permission because the
    /// session ended sends the user back to sign-in.
    /// </summary>
    protected Task RunAsync(Func<Task> action) => RunCoreAsync(action, clearMessage: true);

    private async Task RunCoreAsync(Func<Task> action, bool clearMessage)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        if (clearMessage)
        {
            Message = null;
        }

        try
        {
            await action().ConfigureAwait(true);
        }
        catch (AuthorizationDeniedException ex) when (ex.Reason is DenialReason.NotSignedIn or DenialReason.SessionExpired or DenialReason.AccountDisabled)
        {
            Shell.ShowSignIn("Your session has ended. Please sign in again.");
        }
        catch (AuthorizationDeniedException ex) when (ex.Reason == DenialReason.SessionLocked)
        {
            Shell.ShowLock();
        }
        catch (AuthorizationDeniedException ex)
        {
            Message = ex.Message;
        }
        catch (DomainValidationException ex)
        {
            Message = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            // Services use this for "not now" refusals, such as exporting a session still recording.
            Message = ex.Message;
        }
        catch (ArgumentException ex)
        {
            Message = ex.Message;
        }
        catch (IOException ex)
        {
            DesktopLog.OperationFailed(logger, ex, GetType().Name);
            Message = "A file could not be read or written: " + ex.Message;
        }
        catch (PersistenceException ex) when (ex.Kind == PersistenceErrorKind.Duplicate)
        {
            Message = "That name is already in use.";
        }
        catch (PersistenceException ex)
        {
            DesktopLog.OperationFailed(logger, ex, GetType().Name);
            Message = "The database could not complete the request. Details are in the log.";
        }
        finally
        {
            IsBusy = false;
        }

        // Follow-up work queued while busy keeps the message of the work that queued it.
        if (_pending is { } next)
        {
            _pending = null;
            await RunCoreAsync(next, clearMessage: false).ConfigureAwait(true);
        }
    }
}

internal static partial class DesktopLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Error, Message = "A desktop operation failed on {Page}")]
    public static partial void OperationFailed(ILogger logger, Exception exception, string page);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Warning, Message = "Background session check failed")]
    public static partial void SessionCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "A gamepad command for the simulator failed")]
    public static partial void GamepadCommandFailed(ILogger logger, Exception exception);
}
