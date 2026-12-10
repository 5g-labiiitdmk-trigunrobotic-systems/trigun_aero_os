using System.Reflection;
using TrigunAeroOS.Application;
using TrigunAeroOS.Contracts;
using TrigunAeroOS.Domain;
using TrigunAeroOS.Infrastructure;

namespace TrigunAeroOS.Architecture.Tests;

/// <summary>Enforces the dependency direction from blueprint 5.3 and ADR-0002.</summary>
public sealed class LayeringTests
{
    private static readonly Assembly Domain = typeof(DomainAssembly).Assembly;
    private static readonly Assembly Contracts = typeof(ContractsAssembly).Assembly;
    private static readonly Assembly ApplicationLayer = typeof(ApplicationServiceCollectionExtensions).Assembly;
    private static readonly Assembly Infrastructure = typeof(InfrastructureServiceCollectionExtensions).Assembly;

    private static HashSet<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> TrigunReferences(Assembly assembly) =>
        References(assembly).Where(n => n.StartsWith("TrigunAeroOS.", StringComparison.Ordinal));

    [Fact]
    public void Domain_references_no_other_layer_or_framework_package()
    {
        Assert.Empty(TrigunReferences(Domain));
        Assert.DoesNotContain(References(Domain), n => n.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal));
    }

    [Fact]
    public void Contracts_reference_no_other_layer()
    {
        Assert.Empty(TrigunReferences(Contracts));
    }

    [Fact]
    public void Application_references_only_domain_and_contracts()
    {
        Assert.Subset(
            new HashSet<string>(StringComparer.Ordinal) { "TrigunAeroOS.Domain", "TrigunAeroOS.Contracts" },
            TrigunReferences(ApplicationLayer).ToHashSet(StringComparer.Ordinal));
    }

    [Fact]
    public void Infrastructure_does_not_reference_desktop()
    {
        Assert.DoesNotContain("TrigunAeroOS", References(Infrastructure));
        Assert.DoesNotContain("TrigunAeroOS.Desktop", References(Infrastructure));
    }

    [Theory]
    [InlineData("PresentationFramework")]
    [InlineData("PresentationCore")]
    [InlineData("WindowsBase")]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("System.IO.Ports")]
    [InlineData("Serilog")]
    [InlineData("Konscious.Security.Cryptography.Argon2")]
    [InlineData("NetTopologySuite")]
    [InlineData("NetTopologySuite.IO.GeoJSON4STJ")]
    public void Core_layers_do_not_reference_ui_storage_or_transport_libraries(string forbidden)
    {
        foreach (var assembly in new[] { Domain, Contracts, ApplicationLayer })
        {
            Assert.DoesNotContain(forbidden, References(assembly));
        }
    }

    [Fact]
    public void Password_hasher_is_reached_only_through_its_interface()
    {
        // Swapping the hashing library must not touch Application or Desktop code (ADR-0009).
        var hasher = Infrastructure.GetType("TrigunAeroOS.Infrastructure.Security.Argon2idPasswordHasher", throwOnError: true)!;
        Assert.False(hasher.IsPublic);
        Assert.Contains(typeof(TrigunAeroOS.Application.Abstractions.Security.IPasswordHasher), hasher.GetInterfaces());
    }

    [Fact]
    public void Telemetry_transports_are_receive_only()
    {
        // Blueprint 11.2 and the Phase 4 guardrail: no code path may send anything to a vehicle.
        var transport = typeof(TrigunAeroOS.Application.Abstractions.Telemetry.ITelemetryTransport);
        var members = transport.GetMethods().Select(m => m.Name).Concat(transport.GetProperties().Select(p => p.Name)).Order(StringComparer.Ordinal);
        Assert.Equal(["Description", "OpenAsync", "ReadAsync", "get_Description"], members);
        Assert.Equal([typeof(IAsyncDisposable)], transport.GetInterfaces());
    }

    [Fact]
    public void No_type_in_any_layer_offers_a_write_or_send_to_a_vehicle()
    {
        var suspicious = new[] { "Send", "Write", "Command", "Arm", "Takeoff", "Upload" };
        var transportTypes = Infrastructure.GetTypes()
            .Where(t => t.Namespace?.StartsWith("TrigunAeroOS.Infrastructure.Telemetry", StringComparison.Ordinal) == true);
        foreach (var type in transportTypes.Where(t => typeof(TrigunAeroOS.Application.Abstractions.Telemetry.ITelemetryTransport).IsAssignableFrom(t)))
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name);
            Assert.DoesNotContain(methods, m => suspicious.Any(s => m.StartsWith(s, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void Replay_has_no_path_to_a_transport_or_the_live_connection()
    {
        // Phase 5 acceptance: replay cannot issue commands. It cannot even hold a live link.
        var forbidden = new[]
        {
            typeof(TrigunAeroOS.Application.Abstractions.Telemetry.ITelemetryTransport),
            typeof(TrigunAeroOS.Application.Telemetry.TelemetryConnectionManager),
        };
        var replayTypes = ApplicationLayer.GetTypes()
            .Where(t => t.Namespace == "TrigunAeroOS.Application.Replay")
            .ToList();
        Assert.NotEmpty(replayTypes);
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in replayTypes)
        {
            var used = type.GetFields(all).Select(f => f.FieldType)
                .Concat(type.GetProperties(all).Select(p => p.PropertyType))
                .Concat(type.GetConstructors(all).SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
                .Concat(type.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)));
            foreach (var t in used)
            {
                Assert.DoesNotContain(t, forbidden);
            }
        }
    }

    [Fact]
    public void Video_providers_are_receive_only()
    {
        // VID-001: no camera, gimbal or payload control.
        var provider = typeof(TrigunAeroOS.Application.Abstractions.Video.IVideoProvider);
        var feed = typeof(TrigunAeroOS.Application.Abstractions.Video.IVideoFeed);
        Assert.Equal(["Capabilities", "Name", "OpenAsync", "get_Capabilities", "get_Name"], provider.GetMethods().Select(m => m.Name).Concat(provider.GetProperties().Select(p => p.Name)).Order(StringComparer.Ordinal));
        Assert.Equal(["ReadFrameAsync"], feed.GetMethods().Select(m => m.Name));
    }
}
