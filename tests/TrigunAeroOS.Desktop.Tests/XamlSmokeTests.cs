using System.Windows;
using TrigunAeroOS.Desktop.ViewModels.Pages;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// Loads the theme and builds every page template, so a missing or misspelt resource fails here
/// instead of crashing the application when a screen opens.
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
    public void Theme_loads_and_every_page_template_builds() => WpfThread.Run(() =>
    {
        var app = System.Windows.Application.Current;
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
            Assert.NotNull(template.LoadContent());
        }

        return Task.CompletedTask;
    });
}
