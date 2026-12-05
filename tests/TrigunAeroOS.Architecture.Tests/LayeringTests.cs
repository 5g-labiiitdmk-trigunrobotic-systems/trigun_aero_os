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
}
