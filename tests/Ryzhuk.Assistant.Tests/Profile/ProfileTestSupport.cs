using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.AssistantPersona;

/// <summary>A <see cref="ProfileService"/> over a real store, audit ledger and secret scan in a temp directory.</summary>
internal sealed class ProfileRig : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-profile-" + Guid.NewGuid().ToString("n"));

    public ProfileRig(string? existingFile = null)
    {
        Directory.CreateDirectory(_root);
        Paths = new AssistantDataPaths(_root);
        if (existingFile is not null)
        {
            File.WriteAllText(Paths.ProfilePath, existingFile);
        }

        Audit = new AuditLedger(Paths);
        Redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        Stop = new CapabilityEmergencyStop();
        Store = new ProfileStore(Paths, Redactor);
        Service = new ProfileService(Store, Audit, Stop, TimeProvider.System);
    }

    public AssistantDataPaths Paths { get; }

    public AuditLedger Audit { get; }

    public SecretRedactor Redactor { get; }

    public CapabilityEmergencyStop Stop { get; }

    public ProfileStore Store { get; }

    public ProfileService Service { get; }

    public static ProfileInput Input(string name = "Ada", string address = "lei", string tone = "formale", string style = "breve", params string[] traits) =>
        new(name, address, tone, style, traits.Length == 0 ? ["calma"] : traits);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);
}
