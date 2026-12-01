using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>
/// Cartella dati del servizio: RYZHUK_ASSISTANT_DATA se impostata, altrimenti
/// LocalApplicationData/RyzhukAssistant (contratto T-013, "Dati").
/// </summary>
public sealed class AssistantDataPaths
{
    public string RootDirectory { get; }

    private readonly string? _missionsRootOverride;
    private readonly string? _codingWorkRootOverride;

    /// <summary>Optional environment variable that moves the coding-task work root (see <see cref="CodingWorkDirectory"/>).</summary>
    public const string CodingWorkDirectoryVariable = "RYZHUK_ASSISTANT_CODING_WORK_DIR";

    /// <param name="overrideRoot">Radice dati esplicita (test).</param>
    /// <param name="missionsRootOverride">Radice missioni esplicita: ha la precedenza su RYZHUK_ASSISTANT_MISSIONS_DIR (i test la passano per non dipendere dall'ambiente del processo). null = comportamento di produzione.</param>
    /// <param name="codingWorkRootOverride">Explicit coding-task work root: takes precedence over RYZHUK_ASSISTANT_CODING_WORK_DIR (tests). null = production behaviour.</param>
    public AssistantDataPaths(string? overrideRoot = null, string? missionsRootOverride = null, string? codingWorkRootOverride = null)
    {
        _missionsRootOverride = missionsRootOverride;
        _codingWorkRootOverride = codingWorkRootOverride;
        RootDirectory = ResolveRootDirectory(overrideRoot);

        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(AuditDirectory);
        Directory.CreateDirectory(EventsDirectory);
    }

    /// <summary>
    /// Data root without touching the disk: the explicit root, else RYZHUK_ASSISTANT_DATA, else LocalApplicationData/RyzhukAssistant.
    /// Read-only clients (the tray app, TASK-022b) use it so that they never create the folders the constructor creates.
    /// </summary>
    public static string ResolveRootDirectory(string? overrideRoot = null) =>
        overrideRoot
        ?? Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RyzhukAssistant");

    /// <summary>File name of the protected owner token inside the data root.</summary>
    public const string OwnerTokenFileName = "owner.token";

    /// <summary>File name of the SQLite database inside the data root.</summary>
    public const string DatabaseFileName = "assistant.db";

    /// <summary>Folder name of the persistent event log inside the data root.</summary>
    public const string EventsDirectoryName = "events";

    /// <summary>File name of the record of the last successful backup inside the data root (TASK-032a).</summary>
    public const string BackupRecordFileName = "backup-last.json";

    /// <summary>File name of the marker that exists only while a host process runs (TASK-032b); a marker found at start means the previous run did not shut down cleanly.</summary>
    public const string RunMarkerFileName = "run.marker.json";

    /// <summary>File name of the persisted count of consecutive unclean starts (TASK-032b).</summary>
    public const string RecoveryStateFileName = "recovery-state.json";

    /// <summary>File name of the last known good configuration (TASK-032b).</summary>
    public const string LastKnownGoodConfigFileName = "config.lkg.json";

    /// <summary>Prefix and suffix of the preserved copies of an invalid stored configuration: <c>config.invalid-&lt;utc&gt;.json</c>.</summary>
    public const string InvalidConfigFilePrefix = "config.invalid-";

    public string DatabasePath => Path.Combine(RootDirectory, DatabaseFileName);

    /// <summary>When, where and how big the last successful backup was; written by <c>BackupService</c>, read by the health doctor.</summary>
    public string BackupRecordPath => Path.Combine(RootDirectory, BackupRecordFileName);

    /// <summary>Run marker written at start and removed on graceful shutdown; see <c>RecoveryController</c>.</summary>
    public string RunMarkerPath => Path.Combine(RootDirectory, RunMarkerFileName);

    /// <summary>Consecutive unclean starts counter; see <c>RecoveryController</c>.</summary>
    public string RecoveryStatePath => Path.Combine(RootDirectory, RecoveryStateFileName);

    /// <summary>Copy of the configuration taken after a healthy run; used instead of an invalid stored configuration.</summary>
    public string LastKnownGoodConfigPath => Path.Combine(RootDirectory, LastKnownGoodConfigFileName);

    public string AuditDirectory => Path.Combine(RootDirectory, "audit");

    /// <summary>Persistent event log (TASK-005 step 4): one <c>events-YYYYMMDD.jsonl</c> per UTC day, see <c>EventLogStore</c>.</summary>
    public string EventsDirectory => Path.Combine(RootDirectory, EventsDirectoryName);

    public string AuditLogPath =>Path.Combine(AuditDirectory, "audit.jsonl");

    public string AuditKeyPath => Path.Combine(RootDirectory, "audit.key");

    /// <summary>Folder of the owner-verification state (TRUST2): the trust database, the rules signing key and the enforced marker.</summary>
    public string TrustDirectory => Path.Combine(RootDirectory, "trust");

    public string TrustDatabasePath => Path.Combine(TrustDirectory, "trust.db");

    public string TrustRulesKeyPath => Path.Combine(TrustDirectory, "rules-signing.key");

    public string TrustEnforcedMarkerPath => Path.Combine(TrustDirectory, "enforced.marker");

    /// <summary>Ed25519 seed of the audit receipts, protected by <c>LocalSecretBox</c> like <see cref="AuditKeyPath"/> (RECEIPT1).</summary>
    public string AuditReceiptKeyPath => Path.Combine(RootDirectory, "audit-receipt.key");

    /// <summary>Public half of the receipt key, raw 32 bytes as base64 text, next to the log: enough to verify the history, not to write it.</summary>
    public string AuditReceiptStartPath => Path.Combine(AuditDirectory, "audit-receipt.start");

    /// <summary>Public half of the receipt key, see <see cref="AuditReceiptStartPath"/> for the first signed seq.</summary>
    public string AuditReceiptPublicKeyPath => Path.Combine(AuditDirectory, "audit-receipt.pub");

    /// <summary>Seq and Mac of the last written record, signed with the receipt key: cutting the log tail leaves it pointing at a missing line (RECEIPT3).</summary>
    public string AuditTailCheckpointPath => Path.Combine(AuditDirectory, "audit-tail.checkpoint");

    /// <summary>Write-once copies of <see cref="AuditReceiptStartPath"/> and <see cref="AuditReceiptPublicKeyPath"/> (RECEIPT3).</summary>
    public string AuditPinsDirectory => Path.Combine(AuditDirectory, "pins");

    public string OwnerTokenPath => Path.Combine(RootDirectory, OwnerTokenFileName);

    /// <summary>Fabric peer identity (TASK-019a): Ed25519 public key in clear, private seed protected by <c>LocalSecretBox</c>; see <c>PeerIdentityStore</c>.</summary>
    public string PeerIdentityPath => Path.Combine(RootDirectory, "peer_identity.json");

    /// <summary>Last generated <c>rz.data.hardware_profile</c> (TASK-020); regenerated only when its fingerprint changes; see <c>HardwareProfileService</c>.</summary>
    public string HardwareProfilePath => Path.Combine(RootDirectory, "hardware_profile.json");

    /// <summary>The one retention configuration (TASK-031), written atomically by <c>RetentionSettingsStore</c>; absent = the built-in defaults.</summary>
    public string RetentionSettingsPath => Path.Combine(RootDirectory, "retention.json");

    public string UpdateSettingsPath => Path.Combine(RootDirectory, "update.json");

    public string UpdateStagingDirectory => Path.Combine(RootDirectory, "update-staging");

    /// <summary>The assistant profile (task 048), written atomically by <c>ProfileStore</c>; absent = the first run, which stores a default proposal.</summary>
    public string ProfilePath => Path.Combine(RootDirectory, "profile.json");

    /// <summary>The identity layer (IDENT1): everything the identity store owns lives under this directory, never next to <see cref="ProfilePath"/>.</summary>
    public string IdentityDir => Path.Combine(RootDirectory, "identity");

    public string IdentityDbPath => Path.Combine(IdentityDir, "identity.db");

    public string IdentityInboxDir => Path.Combine(IdentityDir, "inbox");

    public string IdentityImportDropDir => Path.Combine(IdentityDir, "import");

    /// <summary>The owner's global caps for level 4 missions (TASK-044b1), written atomically by <c>MissionLimitsStore</c>; absent = no caps = level 4 denied (there is no built-in default).</summary>
    public string MissionLimitsPath => Path.Combine(RootDirectory, "mission-limits.json");

    /// <summary>
    /// Radice dei cloni isolati e dei bundle delle missioni (T-061f, ADR-114):
    /// RYZHUK_ASSISTANT_MISSIONS_DIR se impostata a un percorso ASSOLUTO, altrimenti
    /// &lt;dati&gt;/missions. Punto di configurazione nato dal collaudo reale del 28/09:
    /// Docker Desktop su Windows puo' non vedere i file creati sotto %LOCALAPPDATA%
    /// (la cartella montata nel contenitore risulta vuota) — qui si sposta la radice
    /// su una cartella che Docker condivide davvero, senza toccare il resto dei dati.
    /// </summary>
    public string MissionsDirectory => ResolveMissionsDirectory(RootDirectory, _missionsRootOverride ?? Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_MISSIONS_DIR"));

    /// <summary>Decisione pura (testabile): un valore relativo o vuoto e' ignorato, mai interpretato rispetto alla cartella corrente del processo.</summary>
    public static string ResolveMissionsDirectory(string rootDirectory, string? configured) =>
        !string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured.Trim())
            ? Path.GetFullPath(configured.Trim())
            : Path.Combine(rootDirectory, "missions");

    /// <summary>
    /// Work root of the approved coding tasks (TASK-003c): the clones live in <c>&lt;work&gt;/coding-tasks/&lt;id&gt;</c>.
    /// It is deliberately NOT under the data directory, because the inline Claude Code policy denies reads of the whole
    /// data directory and an agent working in a denied folder can do nothing. RYZHUK_ASSISTANT_CODING_WORK_DIR when set,
    /// otherwise the sibling <c>&lt;data folder name&gt;-work</c> of the data directory.
    /// </summary>
    /// <exception cref="InvalidOperationException">The configured value is not an absolute local path (no relative, UNC or device paths), or no sibling can be derived.</exception>
    public string CodingWorkDirectory => ResolveCodingWorkDirectory(RootDirectory, _codingWorkRootOverride ?? Environment.GetEnvironmentVariable(CodingWorkDirectoryVariable));

    /// <summary>Pure decision (testable). A configured value that is not a plain absolute local path fails closed instead of silently falling back.</summary>
    public static string ResolveCodingWorkDirectory(string rootDirectory, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var candidate = configured.Trim();
            if (!Path.IsPathFullyQualified(candidate) || LocalPathGuard.TryGetLocalFullPath(candidate) is not { } full)
            {
                throw new InvalidOperationException(
                    $"{CodingWorkDirectoryVariable} must be an absolute local path (no relative, UNC or device paths).");
            }

            return Path.TrimEndingDirectorySeparator(full);
        }

        var data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
        var parent = Path.GetDirectoryName(data);
        var name = Path.GetFileName(data);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
        {
            throw new InvalidOperationException(
                $"The data directory has no parent folder to place the coding work directory next to; set {CodingWorkDirectoryVariable}.");
        }

        return Path.Combine(parent, name + "-work");
    }

    /// <summary>Copia locale di sola lettura dei profili dei modelli locali di Ryzhuk OS (T-041b, RFC-011 §3.2/RFC-008 D7).</summary>
    public string LocalModelProfilesCachePath => Path.Combine(RootDirectory, "local_model_profiles_cache.json");

    /// <summary>Model parameter proposals (TASK-021): <c>pending/</c> holds the values an open approval is bound to, <c>applied/</c> the pre-image of every profile an approval was about to change; see <c>ModelProposalService</c>.</summary>
    public string ModelProposalsDirectory => Path.Combine(RootDirectory, "model_proposals");
}
