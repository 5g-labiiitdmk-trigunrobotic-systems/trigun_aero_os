using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Video;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>
/// The video stream. Only the built-in test pattern exists: real sources and codecs wait for an
/// owner decision and a licence review (ADR-0011). Video is receive-only.
/// </summary>
public sealed partial class LiveFeedViewModel : PageViewModel
{
    public LiveFeedViewModel(ShellViewModel shell)
        : base(shell, shell.Logger)
    {
        Live = shell.Live;
    }

    public LiveStatusViewModel Live { get; }

    public string SourceNote { get; } = "EO and IR cameras are not supported yet. The only source is a built-in test pattern used to check frame handling, stalls and reconnects.";

    [RelayCommand]
    private Task ConnectAsync() => RunAsync(async () =>
    {
        await Services.Video.ConnectAsync(new VideoSourceProfile("TestPattern"), None).ConfigureAwait(true);
        Message = "Test pattern opened.";
    });

    [RelayCommand]
    private Task DisconnectAsync() => RunAsync(async () =>
    {
        await Services.Video.DisconnectAsync(None).ConfigureAwait(true);
        Message = "Video closed.";
    });

    [RelayCommand]
    private Task RecordAsync() => RunAsync(async () =>
    {
        var decision = await Services.Video.RequestRecordingAsync(None).ConfigureAwait(true);
        Message = decision.Reason;
    });
}
