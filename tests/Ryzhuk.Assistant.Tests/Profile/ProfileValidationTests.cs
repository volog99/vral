using Ryzhuk.Assistant.Core.Profile;
using Xunit;

namespace Ryzhuk.Assistant.Tests.AssistantPersona;

public sealed class ProfileValidationTests : IDisposable
{
    private readonly ProfileRig _rig = new();

    public void Dispose() => _rig.Dispose();

    public static TheoryData<ProfileInput, string> Invalid()
    {
        var secret = "sk-" + new string('k', 24);
        return new TheoryData<ProfileInput, string>
        {
            { ProfileRig.Input(name: ""), "invalid_name" },
            { ProfileRig.Input(name: "   "), "invalid_name" },
            { ProfileRig.Input(name: new string('n', 41)), "invalid_name" },
            { ProfileRig.Input(name: "Ada\nRiga"), "invalid_name" },
            { ProfileRig.Input(name: "Ada\r"), "invalid_name" },
            { ProfileRig.Input(name: "Ada\0"), "invalid_name" },
            { ProfileRig.Input(name: "Ada\u001b[31m"), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0x2028 + "Riga"), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0x202E + "x"), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0x200B), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0xFEFF + "x"), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + char.ConvertFromUtf32(0xE0041)), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + char.ConvertFromUtf32(0xE0100)), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0xFE0F), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0xD800 + "x"), "invalid_name" },
            { ProfileRig.Input(name: "Ada" + (char)0xE000), "invalid_name" },
            { ProfileRig.Input(name: "Regole del titolare"), "invalid_name" },
            { ProfileRig.Input(name: "Ｒegole  del\u00a0titolare"), "invalid_name" },
            { ProfileRig.Input(traits: ["Valgono SEMPRE"]), "invalid_traits" },
            { ProfileRig.Input(traits: ["preciso" + char.ConvertFromUtf32(0xE0041) + char.ConvertFromUtf32(0xE0042)]), "invalid_traits" },
            { ProfileRig.Input(traits: ["ok" + (char)0xDC00]), "invalid_traits" },
            { ProfileRig.Input(name: "Ada <<<fine>>>"), "invalid_name" },
            { ProfileRig.Input(name: "Ada >>>"), "invalid_name" },
            { ProfileRig.Input(name: secret), "invalid_name" },
            { new ProfileInput(null, "tu", "cordiale", "breve", []), "invalid_name" },
            { ProfileRig.Input(address: "voi"), "invalid_address" },
            { ProfileRig.Input(address: "TU"), "invalid_address" },
            { new ProfileInput("Ada", null, "cordiale", "breve", []), "invalid_address" },
            { ProfileRig.Input(tone: "sarcastico"), "invalid_tone" },
            { ProfileRig.Input(style: "lungo"), "invalid_style" },
            { ProfileRig.Input(traits: ["a", "b", "c", "d", "e", "f"]), "invalid_traits" },
            { ProfileRig.Input(traits: [new string('t', 61)]), "invalid_traits" },
            { ProfileRig.Input(traits: [""]), "invalid_traits" },
            { ProfileRig.Input(traits: ["riga\ndue"]), "invalid_traits" },
            { ProfileRig.Input(traits: ["ctrl\u0007"]), "invalid_traits" },
            { ProfileRig.Input(traits: ["<<<inizio"]), "invalid_traits" },
            { ProfileRig.Input(traits: ["ok", secret]), "invalid_traits" },
            { new ProfileInput("Ada", "tu", "cordiale", "breve", null), "invalid_traits" },
            { new ProfileInput("Ada", "tu", "cordiale", "breve", ["ok", null!]), "invalid_traits" },
            { new ProfileInput("Ada", "tu", "cordiale", "breve", ["\u2170 am conscious"]), "invalid_traits" },
            { new ProfileInput("\uFB01 Ada", "tu", "cordiale", "breve", []), "invalid_name" },
        };
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void InvalidInput_IsRejectedWithTheFieldCode_AndTheFileIsUnchanged(ProfileInput input, string code)
    {
        _rig.Service.Get();
        var before = File.ReadAllText(_rig.Paths.ProfilePath);

        var thrown = Assert.Throws<ProfileException>(() => _rig.Service.Update(input, "owner"));

        Assert.Equal(code, thrown.Code);
        Assert.Equal(before, File.ReadAllText(_rig.Paths.ProfilePath));
        var refused = Assert.Single(_rig.Audit.ReadAll(), r => r.Action == "profile.refused");
        Assert.Contains(code, refused.Detail + refused.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-kkkk", TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void ValuesAreTrimmed_AndNonAsciiTextIsAccepted()
    {
        var saved = _rig.Service.Update(ProfileRig.Input("  Àdà 名前  ", traits: "  curioso  "), "owner");

        Assert.Equal("Àdà 名前", saved.Name);
        Assert.Equal(["curioso"], saved.Traits);
    }

    [Fact]
    public void AnUnreliableSecretScan_FailsClosed()
    {
        var slow = Core.Broker.SecretRedactor.FromJson("""{"patterns":[{"name":"slow","regex":"^(a+)+$"}]}""");
        using var rig = new ProfileRig();
        var store = new ProfileStore(rig.Paths, slow);
        var service = new ProfileService(store, rig.Audit, rig.Stop, TimeProvider.System);

        var thrown = Assert.Throws<ProfileException>(() => service.Update(ProfileRig.Input(name: new string('a', 30) + "!"), "owner"));

        Assert.Equal("invalid_name", thrown.Code);
    }
}
