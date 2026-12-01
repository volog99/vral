using NetArchTest.Rules;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class FactorCatalogTests
{
    [Fact]
    public void FactorId_HasExactlyABC()
    {
        Assert.Equal(["A", "B", "C"], Enum.GetNames<FactorId>());
    }

    [Fact]
    public void Registry_RejectsDuplicateVerifier()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new FactorRegistry([new FakeFactorVerifier(FactorId.A), new FakeFactorVerifier(FactorId.A)]));
    }

    [Fact]
    public void Registry_UnknownFactor_ReturnsNull()
    {
        var registry = new FactorRegistry([new FakeFactorVerifier(FactorId.A)]);
        Assert.NotNull(registry.Get(FactorId.A));
        Assert.Null(registry.Get(FactorId.C));
        Assert.Null(registry.Get((FactorId)42));
    }

    private const string TrustNamespace = "Ryzhuk.Assistant.Core.Security.Trust";

    internal static bool IsInTrustNamespace(string? ns) =>
        ns is not null && (ns == TrustNamespace || ns.StartsWith(TrustNamespace + ".", StringComparison.Ordinal));

    private static List<Type> VerifiersOutsideTrust(System.Reflection.Assembly assembly) =>
        Types.InAssembly(assembly).That().ImplementInterface(typeof(IFactorVerifier)).GetTypes()
            .Where(t => !IsInTrustNamespace(t.Namespace))
            .ToList();

    [Theory]
    [InlineData("Ryzhuk.Assistant.Core.Security.Trust", true)]
    [InlineData("Ryzhuk.Assistant.Core.Security.Trust.Sub", true)]
    [InlineData("Ryzhuk.Assistant.Core.Security.TrustedDevices", false)]
    [InlineData("Ryzhuk.Assistant.Core.Security.Trusted", false)]
    [InlineData("Ryzhuk.Assistant.Core.Security", false)]
    [InlineData(null, false)]
    public void TrustNamespaceCheck_AcceptsOnlyTheNamespaceAndItsChildren(string? ns, bool expected)
    {
        Assert.Equal(expected, IsInTrustNamespace(ns));
    }

    [Fact]
    public void NoFactorTypeOutsideTheCatalog()
    {
        Assert.Empty(VerifiersOutsideTrust(typeof(IFactorVerifier).Assembly));
    }

    [Fact]
    public void NoFactorTypeRule_CanSeeAViolation()
    {
        // The test assembly holds fakes outside the Trust namespace of Core: the same rule must report them.
        Assert.Contains(typeof(FakeFactorVerifier), VerifiersOutsideTrust(typeof(FactorCatalogTests).Assembly));
    }
}
