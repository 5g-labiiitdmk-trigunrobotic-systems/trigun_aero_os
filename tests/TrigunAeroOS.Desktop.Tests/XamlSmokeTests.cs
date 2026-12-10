using System.Runtime.ExceptionServices;
using System.Windows;
using TrigunAeroOS.Desktop.ViewModels.Pages;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// Loads the theme and builds every page template, so a missing or misspelt resource fails here
/// instead of crashing the application when a screen opens. WPF objects belong to the thread
/// that made them, so everything runs in one test on one STA thread.
/// </summary>
public sealed class XamlSmokeTests
{
    private static readonly Type[] PageTypes =
    [
        typeof(MissionControlViewModel),
        typeof(MissionPlannerViewModel),
        typeof(FlightOperationsViewModel),
        typeof(LiveFeedViewModel),
        typeof(FleetViewModel),
        typeof(DataMediaViewModel),
        typeof(AnalyticsViewModel),
        typeof(GeofenceViewModel),
        typeof(SystemSettingsViewModel),
    ];

    [Fact]
    public void Theme_loads_and_every_page_template_builds()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current as App ?? new App();
            app.InitializeComponent();
            Assert.NotNull(app.TryFindResource("AccentBrush"));
            Assert.NotNull(app.TryFindResource("NavItem"));

            var templates = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/TrigunAeroOS;component/Views/PageTemplates.xaml", UriKind.Absolute),
            };

            foreach (var type in PageTypes)
            {
                var template = templates[new DataTemplateKey(type)] as DataTemplate;
                Assert.True(template is not null, "No template for " + type.Name);
                var root = template.LoadContent();
                Assert.NotNull(root);
            }
        });
    }

    private static void RunOnSta(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
#pragma warning disable CA1031 // Any failure is rethrown on the test thread.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
