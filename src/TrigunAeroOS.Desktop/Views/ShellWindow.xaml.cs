using System.Windows.Input;
using System.Windows.Threading;
using TrigunAeroOS.Desktop.ViewModels;

namespace TrigunAeroOS.Desktop.Views;

/// <summary>
/// The main window. Code-behind only forwards input and timer ticks to the view model, which
/// owns every decision about the session and the live picture.
/// </summary>
public partial class ShellWindow
{
    /// <summary>How often the idle and absolute timeouts are checked.</summary>
    private static readonly TimeSpan SessionCheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>How often live values are copied from memory to the screen (twice a second).</summary>
    private static readonly TimeSpan LiveRefreshInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>How often the gamepad is read while the controllable simulator is connected (20 times a second).</summary>
    private static readonly TimeSpan GamepadPollInterval = TimeSpan.FromMilliseconds(50);

    private readonly ShellViewModel _viewModel;
    private readonly DispatcherTimer _sessionTimer;
    private readonly DispatcherTimer _liveTimer;
    private readonly DispatcherTimer _gamepadTimer;

    public ShellWindow(ShellViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.ApplyTheme();

        _sessionTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = SessionCheckInterval };
        _sessionTimer.Tick += async (_, _) => await _viewModel.CheckSessionAsync().ConfigureAwait(true);
        _sessionTimer.Start();

        _liveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = LiveRefreshInterval };
        _liveTimer.Tick += async (_, _) => await _viewModel.TickAsync().ConfigureAwait(true);
        _liveTimer.Start();

        _gamepadTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = GamepadPollInterval };
        _gamepadTimer.Tick += async (_, _) => await _viewModel.PollGamepadAsync().ConfigureAwait(true);
        _gamepadTimer.Start();

        Closed += (_, _) =>
        {
            _sessionTimer.Stop();
            _liveTimer.Stop();
            _gamepadTimer.Stop();
        };
    }

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        await _viewModel.NotifyUserActivityAsync().ConfigureAwait(true);
    }

    protected override async void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        await _viewModel.NotifyUserActivityAsync().ConfigureAwait(true);
    }
}
