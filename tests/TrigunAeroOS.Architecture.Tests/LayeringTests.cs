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
    public void Simulator_controls_have_no_path_to_a_transport_port_or_network()
    {
        // ADR-0017: the flight buttons and the gamepad fly the built-in simulator only. The
        // simulator-control types may read the live link's state, but may not hold a transport,
        // a channel factory, a serial port or a socket, so they cannot reach a real vehicle.
        var forbidden = new[]
        {
            typeof(TrigunAeroOS.Application.Abstractions.Telemetry.ITelemetryTransport),
            typeof(TrigunAeroOS.Application.Abstractions.Telemetry.ITelemetryChannelFactory),
        };
        var types = ApplicationLayer.GetTypes()
            .Where(t => t.Namespace is "TrigunAeroOS.Application.Simulation" or "TrigunAeroOS.Application.Abstractions.Simulation" or "TrigunAeroOS.Application.Abstractions.Input")
            .ToList();
        Assert.Contains(types, t => t.Name == "SimulatorControlService");
        Assert.Contains(types, t => t.Name == "GamepadSimulatorControl");
        foreach (var t in types.SelectMany(UsedTypes))
        {
            Assert.DoesNotContain(t, forbidden);
            Assert.False(t.Namespace?.StartsWith("System.IO.Ports", StringComparison.Ordinal) == true, t.FullName);
            Assert.False(t.Namespace?.StartsWith("System.Net", StringComparison.Ordinal) == true, t.FullName);
        }

        // The simulated vehicle and its transport live in their own namespace and never touch a port or socket.
        var simulation = Infrastructure.GetTypes()
            .Where(t => t.Namespace == "TrigunAeroOS.Infrastructure.Simulation" || t.Name.StartsWith("ControllableSimulator", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(simulation);
        foreach (var t in simulation.SelectMany(UsedTypes))
        {
            Assert.False(t.Namespace?.StartsWith("System.IO.Ports", StringComparison.Ordinal) == true, t.FullName);
            Assert.False(t.Namespace?.StartsWith("System.Net", StringComparison.Ordinal) == true, t.FullName);
        }
    }

    [Fact]
    public void Real_vehicle_links_never_write_to_the_port_or_send_on_the_socket()
    {
        // ADR-0017: serial and UDP links are receive-only. Checked on the IL: no call to any
        // SerialPort.Write*, Stream.Write* or UdpClient/Socket Send* method.
        var links = Infrastructure.GetTypes()
            .Where(t => t.Name is "SerialPortTransport" or "UdpListenTransport")
            .ToList();
        Assert.Equal(2, links.Count);
        var reads = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in links.SelectMany(t => t.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public).Prepend(t)))
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                foreach (var called in CalledMethods(method))
                {
                    var owner = called.DeclaringType?.FullName ?? string.Empty;
                    var isWrite = called.Name.StartsWith("Write", StringComparison.Ordinal) || called.Name.StartsWith("Send", StringComparison.Ordinal) || called.Name.StartsWith("BeginSend", StringComparison.Ordinal);
                    var isIo = owner.StartsWith("System.IO", StringComparison.Ordinal) || owner.StartsWith("System.Net", StringComparison.Ordinal);
                    Assert.False(isWrite && isIo, $"{type.Name}.{method.Name} calls {owner}.{called.Name}");
                    if (isIo && (called.Name.StartsWith("Read", StringComparison.Ordinal) || called.Name.StartsWith("Receive", StringComparison.Ordinal)))
                    {
                        reads.Add(owner + "." + called.Name);
                    }
                }
            }
        }

        // The scan must actually see the links' I/O, or it would pass by finding nothing.
        Assert.Contains(reads, r => r.StartsWith("System.IO.Ports.SerialPort.Read", StringComparison.Ordinal));
        Assert.Contains(reads, r => r.StartsWith("System.Net.Sockets.UdpClient.Receive", StringComparison.Ordinal));
    }

    private static IEnumerable<Type> UsedTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetFields(all).Select(f => f.FieldType)
            .Concat(type.GetProperties(all).Select(p => p.PropertyType))
            .Concat(type.GetConstructors(all).SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
            .Concat(type.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)));
    }

    /// <summary>Methods called by a method body, read from its IL (call, callvirt and newobj operands).</summary>
    private static IEnumerable<MethodBase> CalledMethods(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        // Scan for call (0x28), callvirt (0x6F) and newobj (0x73) followed by a 4-byte token.
        // Opcode-accurate decoding is not needed: a false token simply fails to resolve.
        for (var i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] is not (0x28 or 0x6F or 0x73))
            {
                continue;
            }

            var token = BitConverter.ToInt32(il, i + 1);
            MethodBase? resolved;
            try
            {
                resolved = method.Module.ResolveMethod(token, method.DeclaringType?.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null);
            }
            catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or MissingMethodException or TypeLoadException)
            {
                resolved = null;
            }

            if (resolved is not null)
            {
                yield return resolved;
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
