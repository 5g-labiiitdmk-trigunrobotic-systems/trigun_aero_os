using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// One STA thread with a running dispatcher and the application object, shared by every WPF
/// test. WPF objects belong to the thread that made them, and a process can hold only one
/// application, so all window work is marshalled here one test at a time.
/// </summary>
internal static class WpfThread
{
    private static readonly Lazy<Dispatcher> Instance = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public static void Run(Func<Task> test)
    {
        var dispatcher = Instance.Value;
        OneAtATime.Wait();
        try
        {
            var operation = dispatcher.InvokeAsync(test);
            operation.Task.Unwrap().GetAwaiter().GetResult();
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    /// <summary>Lets queued layout, binding and render work run.</summary>
    public static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        ExceptionDispatchInfo? failure = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
            }
#pragma warning disable CA1031 // Reported on the test thread.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                ready.Set();
            }

            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WPF test thread",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        failure?.Throw();
        return dispatcher!;
    }
}
