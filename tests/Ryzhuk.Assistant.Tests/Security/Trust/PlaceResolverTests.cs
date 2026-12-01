using NetArchTest.Rules;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class PlaceResolverTests
{
    private const PlaceSignal Home = PlaceSignal.ConsoleSession | PlaceSignal.PcDeviceKeyVerified | PlaceSignal.HomeNetworkMatched;
    private const PlaceSignal Phone = PlaceSignal.PhoneSignatureVerified | PlaceSignal.PhoneIntegrityOk;

    [Theory]
    [InlineData(Home, Place.Casa)]
    [InlineData(Home | Phone, Place.Casa)]
    [InlineData(PlaceSignal.ConsoleSession | PlaceSignal.PcDeviceKeyVerified, Place.Sconosciuto)]
    [InlineData(PlaceSignal.PcDeviceKeyVerified | PlaceSignal.HomeNetworkMatched, Place.Sconosciuto)]
    [InlineData(PlaceSignal.ConsoleSession | PlaceSignal.HomeNetworkMatched, Place.Sconosciuto)]
    [InlineData(Phone, Place.Fuori)]
    [InlineData(PlaceSignal.PhoneSignatureVerified, Place.Sconosciuto)]
    [InlineData(PlaceSignal.PhoneIntegrityOk, Place.Sconosciuto)]
    [InlineData(PlaceSignal.None, Place.Sconosciuto)]
    [InlineData(Home | PlaceSignal.NewDeviceOrNetwork, Place.Sconosciuto)]
    [InlineData(Phone | PlaceSignal.NewDeviceOrNetwork, Place.Sconosciuto)]
    [InlineData((PlaceSignal)(-1), Place.Sconosciuto)]
    public void Resolve_FollowsSpecSection5(PlaceSignal signal, Place expected) => Assert.Equal(expected, PlaceResolver.Resolve(signal));

    [Fact]
    public void PlaceTypes_DoNotDependOnOriginHeaders()
    {
        var result = Types.InAssembly(typeof(PlaceResolver).Assembly).That().ResideInNamespace("Ryzhuk.Assistant.Core.Security.Trust")
            .ShouldNot().HaveDependencyOnAny(typeof(ActionOrigin).FullName!, typeof(OriginChannel).FullName!, typeof(ActionOriginType).FullName!).GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void CallerEvidence_Ignored()
    {
        var forbidden = new[] { typeof(Place), typeof(Place?), typeof(PlaceSignal), typeof(PlaceSignal?), typeof(TrustSnapshot) };
        foreach (var type in new[] { typeof(IZoneAuthorizer), typeof(ITrustEngine), typeof(ZoneAuthorizer) })
        {
            foreach (var method in type.GetMethods().Where(m => m.DeclaringType != typeof(object)))
            {
                if (type == typeof(ITrustEngine) && method.Name == nameof(ITrustEngine.Peek))
                {
                    continue;
                }

                Assert.DoesNotContain(method.GetParameters(), p => forbidden.Contains(p.ParameterType) || p.Name!.Contains("session", StringComparison.OrdinalIgnoreCase));
            }
        }

        // The context a caller fills in carries no place, session or snapshot either.
        foreach (var property in typeof(AuthorizationContext).GetProperties())
        {
            Assert.False(forbidden.Contains(property.PropertyType) || property.Name.Contains("session", StringComparison.OrdinalIgnoreCase), $"AuthorizationContext.{property.Name}");
        }
    }
}
