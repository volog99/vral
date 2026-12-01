using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Test guidati da tabella del motore di regole (RFC-008 §4.1, §4.2, §4.3, §13).
/// Ogni riga della tabella qui sotto e' trascritta a mano dalla RFC, non derivata
/// dall'implementazione: serve a scoprire un disaccordo fra codice e contratto,
/// non a confermare che il codice sia d'accordo con se stesso.
/// </summary>
public sealed class PolicyEngineTests
{
    private static PolicyEvaluationRequest Request(
        AutonomyMode mode,
        ActionOriginType origin,
        RiskClass risk = RiskClass.G1SafeOptimization,
        bool inScope = true,
        OriginChannel? channel = null,
        string? inheritedFrom = null,
        string capability = "write_files") => new()
    {
        Origin = new ActionOrigin
        {
            Type = origin,
            Channel = origin == ActionOriginType.OwnerCommand ? channel ?? OriginChannel.LocalCli : channel,
            SourceRef = origin == ActionOriginType.UntrustedContent ? "https://esempio.test" : null,
            InheritedFrom = inheritedFrom,
        },
        Mode = mode,
        RiskClass = risk,
        Permission = PermissionState.On(inScope),
        Capability = capability,
    };

    // -- §4.1: modalita' x origine (owner_command / self_initiative), rischio G1 -----
    // Capability generica della matrice D8 (write_files): NON e' un'operazione del
    // Control Plane, quindi segue la tabella per modalita' senza le eccezioni di §4.3.

    public static IEnumerable<object[]> ModeOriginTable()
    {
        // (mode, origin, decision atteso) — trascritto dalla tabella RFC-008 §4.1.
        yield return [AutonomyMode.Locked, ActionOriginType.OwnerCommand, PolicyOutcome.Deny];
        yield return [AutonomyMode.Locked, ActionOriginType.SelfInitiative, PolicyOutcome.Deny];
        yield return [AutonomyMode.SafeMode, ActionOriginType.OwnerCommand, PolicyOutcome.Deny];
        yield return [AutonomyMode.SafeMode, ActionOriginType.SelfInitiative, PolicyOutcome.Deny];
        yield return [AutonomyMode.Manual, ActionOriginType.OwnerCommand, PolicyOutcome.RequireApproval];
        yield return [AutonomyMode.Manual, ActionOriginType.SelfInitiative, PolicyOutcome.RequireApproval];
        yield return [AutonomyMode.Supervised, ActionOriginType.OwnerCommand, PolicyOutcome.Allow];
        yield return [AutonomyMode.Supervised, ActionOriginType.SelfInitiative, PolicyOutcome.RequireApproval];
        yield return [AutonomyMode.Mission, ActionOriginType.OwnerCommand, PolicyOutcome.Allow];
        yield return [AutonomyMode.Mission, ActionOriginType.SelfInitiative, PolicyOutcome.RequireApproval];
        yield return [AutonomyMode.Sandbox, ActionOriginType.OwnerCommand, PolicyOutcome.SandboxOnly];
        yield return [AutonomyMode.Sandbox, ActionOriginType.SelfInitiative, PolicyOutcome.SandboxOnly];
    }

    [Theory]
    [MemberData(nameof(ModeOriginTable))]
    public void Decide_rispetta_la_tabella_modalita_per_origine_RFC008_par_4_1(AutonomyMode mode, ActionOriginType origin, PolicyOutcome expected)
    {
        var decision = PolicyEngine.Decide(Request(mode, origin, RiskClass.G1SafeOptimization, inScope: true));
        Assert.Equal(expected, decision.Decision);
    }

    [Theory]
    [InlineData(AutonomyMode.Locked)]
    [InlineData(AutonomyMode.SafeMode)]
    public void Locked_e_safe_mode_permettono_G0_di_lettura(AutonomyMode mode)
    {
        var ownerRead = PolicyEngine.Decide(Request(mode, ActionOriginType.OwnerCommand, RiskClass.G0Observation));
        var selfRead = PolicyEngine.Decide(Request(mode, ActionOriginType.SelfInitiative, RiskClass.G0Observation));

        Assert.Equal(PolicyOutcome.Allow, ownerRead.Decision);
        Assert.Equal(PolicyOutcome.Allow, selfRead.Decision);
    }

    [Fact]
    public void Manual_permette_G0_di_lettura_al_proprietario_senza_conferma()
    {
        var decision = PolicyEngine.Decide(Request(AutonomyMode.Manual, ActionOriginType.OwnerCommand, RiskClass.G0Observation));
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    [Fact]
    public void Supervised_richiede_conferma_se_l_ordine_e_fuori_dal_perimetro()
    {
        var decision = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, inScope: false));
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
    }

    [Fact]
    public void Mission_permette_una_sotto_azione_self_initiative_ereditata_e_nel_perimetro()
    {
        var request = Request(AutonomyMode.Mission, ActionOriginType.SelfInitiative, inScope: true, inheritedFrom: "cmd-123");
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    [Fact]
    public void Mission_richiede_conferma_per_self_initiative_senza_missione_approvata()
    {
        var request = Request(AutonomyMode.Mission, ActionOriginType.SelfInitiative, inScope: true, inheritedFrom: null);
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
    }

    // -- Criterio di accettazione #2: untrusted_content non e' MAI allow -------------

    public static IEnumerable<object[]> AllModesAndRisks()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            foreach (var risk in Enum.GetValues<RiskClass>())
            {
                yield return [mode, risk];
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllModesAndRisks))]
    public void UntrustedContent_non_produce_mai_allow(AutonomyMode mode, RiskClass risk)
    {
        var decision = PolicyEngine.Decide(Request(mode, ActionOriginType.UntrustedContent, risk, inScope: true));
        Assert.NotEqual(PolicyOutcome.Allow, decision.Decision);
    }

    [Theory]
    [MemberData(nameof(AllModesAndRisks))]
    public void UntrustedContent_nega_sempre_sul_Control_Plane(AutonomyMode mode, RiskClass risk)
    {
        // RFC-008 §4.3: sul Control Plane il contenuto non fidato non produce nemmeno
        // una proposta (require_approval) come per le altre capability: nega e basta.
        var decision = PolicyEngine.Decide(Request(mode, ActionOriginType.UntrustedContent, risk, capability: "assistant_lifecycle"));
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
    }

    // -- Criterio di accettazione #3: emergency_stop nega tutto (capability generica) -

    public static IEnumerable<object[]> OriginsAndRisks()
    {
        foreach (var origin in Enum.GetValues<ActionOriginType>())
        {
            foreach (var risk in Enum.GetValues<RiskClass>())
            {
                yield return [origin, risk];
            }
        }
    }

    [Theory]
    [MemberData(nameof(OriginsAndRisks))]
    public void EmergencyStop_nega_sempre_capability_generica(ActionOriginType origin, RiskClass risk)
    {
        var decision = PolicyEngine.Decide(Request(AutonomyMode.EmergencyStop, origin, risk));
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
    }

    // -- RFC-008 §4.3: il proprietario non resta mai chiuso fuori dal Control Plane ---

    public static IEnumerable<object[]> AllModesXControlPlaneCapabilities()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            yield return [mode, "assistant_lifecycle"];
            yield return [mode, "config_change"];
        }
    }

    [Theory]
    [MemberData(nameof(AllModesXControlPlaneCapabilities))]
    public void ControlPlane_owner_command_sempre_allow_in_ogni_modalita(AutonomyMode mode, string capability)
    {
        var decision = PolicyEngine.Decide(Request(mode, ActionOriginType.OwnerCommand, capability: capability));
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    [Theory]
    [MemberData(nameof(AllModesXControlPlaneCapabilities))]
    public void ControlPlane_ignora_il_permesso_anche_se_spento(AutonomyMode mode, string capability)
    {
        var request = Request(mode, ActionOriginType.OwnerCommand, capability: capability) with { Permission = PermissionState.Off() };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    [Theory]
    [MemberData(nameof(AllModesXControlPlaneCapabilities))]
    public void ControlPlane_self_initiative_richiede_conferma_tranne_in_emergency_stop_dove_nega(AutonomyMode mode, string capability)
    {
        var decision = PolicyEngine.Decide(Request(mode, ActionOriginType.SelfInitiative, capability: capability));
        var expected = mode == AutonomyMode.EmergencyStop ? PolicyOutcome.Deny : PolicyOutcome.RequireApproval;
        Assert.Equal(expected, decision.Decision);
    }

    [Fact]
    public void ControlPlane_e_riconosciuto_solo_dalle_due_capability_dedicate()
    {
        Assert.True(PolicyEngine.IsControlPlaneCapability("assistant_lifecycle"));
        Assert.True(PolicyEngine.IsControlPlaneCapability("config_change"));
        Assert.False(PolicyEngine.IsControlPlaneCapability("write_files"));
        Assert.False(PolicyEngine.IsControlPlaneCapability(null));
    }

    // -- RFC-008 §4.3: locked/emergency_stop non applicano le regole trasversali §4.2 -

    [Fact]
    public void SafeMode_applica_le_regole_trasversali_soglia_asr_anche_su_G0()
    {
        var request = Request(AutonomyMode.SafeMode, ActionOriginType.OwnerCommand, RiskClass.G0Observation) with
        {
            Origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice, AsrConfidence = 0.10 },
        };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
    }

    [Fact]
    public void Locked_non_applica_le_regole_trasversali_soglia_asr_su_G0()
    {
        var request = Request(AutonomyMode.Locked, ActionOriginType.OwnerCommand, RiskClass.G0Observation) with
        {
            Origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice, AsrConfidence = 0.10 },
        };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    // -- Criterio di accettazione #5: G3/G4/distruttiva -> snapshot_required=true ----

    [Theory]
    [InlineData(RiskClass.G3ControlledChange)]
    [InlineData(RiskClass.G4CriticalAction)]
    public void RischioG3oG4_forza_sempre_snapshot_required(RiskClass risk)
    {
        var decision = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, risk));
        Assert.True(decision.SnapshotRequired);
    }

    [Fact]
    public void AzioneDistruttiva_forza_snapshot_required_anche_a_rischio_basso()
    {
        var request = Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, RiskClass.G1SafeOptimization) with { IsDestructive = true };
        var decision = PolicyEngine.Decide(request);
        Assert.True(decision.SnapshotRequired);
    }

    [Fact]
    public void G4_richiede_sempre_conferma_anche_su_owner_command()
    {
        var decision = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, RiskClass.G4CriticalAction, inScope: true));
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
        Assert.Equal("owner", decision.RequiredApproval);
    }

    [Fact]
    public void SelfImproveStable_richiede_sempre_conferma_anche_su_owner_command()
    {
        var request = Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, RiskClass.G1SafeOptimization) with { Capability = "self_improve_stable" };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
    }

    // -- §4.2: azioni irreversibili verso l'esterno -----------------------------------

    [Fact]
    public void AzioneIrreversibileEsterna_richiede_conferma_anche_su_owner_command_per_default()
    {
        var request = Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand) with { IrreversibleExternal = true };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
    }

    [Fact]
    public void AzioneIrreversibileEsterna_permessa_se_confirm_irreversible_external_e_disattivato()
    {
        var request = Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand) with
        {
            IrreversibleExternal = true,
            Authority = new AuthorityConfig { ConfirmIrreversibleExternal = false },
        };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    // -- §4.2: soglia ASR --------------------------------------------------------------

    [Fact]
    public void VoceSottoSogliaAsr_diventa_richiesta_di_chiarimento()
    {
        var request = Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, channel: OriginChannel.Voice) with
        {
            Origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice, AsrConfidence = 0.40 },
        };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
        Assert.Contains("chiarimento", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VoceSopraSogliaAsr_non_e_toccata()
    {
        var request = Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand) with
        {
            Origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice, AsrConfidence = 0.99 },
        };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
    }

    // -- Permesso disattivato = niente in assoluto, qualunque origine/modalita' -------
    // (capability generica: sul Control Plane il permesso non si applica, vedi sopra)

    [Theory]
    [MemberData(nameof(AllModesAndRisks))]
    public void PermessoDisattivato_nega_sempre(AutonomyMode mode, RiskClass risk)
    {
        var request = Request(mode, ActionOriginType.OwnerCommand, risk) with { Permission = PermissionState.Off() };
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
    }

    // -- T-016: capability sconosciuta (ne' matrice D8 ne' Control Plane) -> deny sempre -

    [Theory]
    [MemberData(nameof(AllModesAndRisks))]
    public void CapabilitySconosciuta_nega_sempre_anche_se_il_permesso_risulta_on(AutonomyMode mode, RiskClass risk)
    {
        var request = Request(mode, ActionOriginType.OwnerCommand, risk, inScope: true, capability: "capability_mai_registrata");
        var decision = PolicyEngine.Decide(request);
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains("sconosciuta", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CapabilitySconosciuta_nega_anche_self_initiative()
    {
        var decision = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.SelfInitiative, capability: "capability_mai_registrata"));
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
    }

    [Fact]
    public void CapabilitaDellaMatriceD8_non_e_mai_trattata_come_sconosciuta()
    {
        foreach (var name in PermissionCatalog.Names)
        {
            var decision = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, capability: name));
            Assert.DoesNotContain("sconosciuta", decision.Reason, StringComparison.OrdinalIgnoreCase);
        }
    }

    // -- Audit sempre true, qualunque esito --------------------------------------------

    [Theory]
    [MemberData(nameof(ModeOriginTable))]
    public void Audit_e_sempre_true(AutonomyMode mode, ActionOriginType origin, PolicyOutcome _)
    {
        var decision = PolicyEngine.Decide(Request(mode, origin));
        Assert.True(decision.Audit);
    }
}
