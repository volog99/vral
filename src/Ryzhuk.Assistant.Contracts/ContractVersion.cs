namespace Ryzhuk.Assistant.Contracts;

public static class ContractVersion
{
    public const string ProtocolVersion = "1.0";
    public const string PeerIdentityType = "ryzhuk.peer.identity";
    public const string PeerCardType = "ryzhuk.peer.card";
    public const string DevelopmentResultType = "ryzhuk.development.result";
    public const string PeerEnvelopeType = "ryzhuk.peer.envelope";

    // TASK-007 / T-060: development-cycle contracts (registry.md ids; versions as proposed there).
    public const string WorkOrderType = "rz.data.work_order";
    public const string DevelopmentResultVersion = "1.1";
    public const string EvidenceReferenceType = "rz.data.evidence_reference";
    public const string EvidenceReferenceBaseVersion = "1.0";
    public const string EvidenceReferenceVersion = "1.1";
    public const string StructuredFailureType = "rz.data.structured_failure";
    public const string StructuredFailureVersion = "1.0";
}
