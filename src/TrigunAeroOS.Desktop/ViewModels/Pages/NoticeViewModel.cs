using Microsoft.Extensions.Logging.Abstractions;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>A page that only explains why the application cannot continue.</summary>
public sealed class NoticeViewModel : PageViewModel
{
    public NoticeViewModel(ShellViewModel shell, string text)
        : base(shell, NullLogger.Instance)
    {
        Text = text;
    }

    public string Text { get; }
}
