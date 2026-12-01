using System.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public sealed class HetznerSshAdapter(InfrastructureCredentialStore credentials) : IInfrastructureProvider
{
    public InfrastructureProvider Provider => InfrastructureProvider.HetznerSsh;

    public async Task<InfrastructureOperationResult> ExecuteAsync(
        InfrastructureOperation operation,
        CancellationToken cancellationToken = default)
    {
        if (operation.Risk != InfrastructureRisk.ReadOnly)
            throw new InvalidOperationException("SSH adapter currently implements read-only inventory only.");

        var endpoint = ExtractHost(operation.TargetId);
        var command = operation.Operation switch
        {
            "server.inventory.read" => "uname -a",
            "server.health.read" => "uptime",
            "server.disk.read" => "df -h",
            "server.memory.read" => "free -h",
            "server.containers.read" => "docker ps --format '{{.Names}}\t{{.Status}}'",
            _ => throw new InvalidOperationException("Unsupported SSH read-only operation.")
        };

        var user = credentials.Get("ssh.user") ?? "root";
        var key = credentials.Get("ssh.private_key_path");
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("SSH key path is not configured locally.");

        var psi = new ProcessStartInfo("ssh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-o"); psi.ArgumentList.Add("BatchMode=yes");
        psi.ArgumentList.Add("-o"); psi.ArgumentList.Add("StrictHostKeyChecking=yes");
        psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(key);
        psi.ArgumentList.Add($"{user}@{endpoint}");
        psi.ArgumentList.Add(command);

        using var process = WindowsJobLauncher.StartUncontained(psi) ?? throw new InvalidOperationException("Unable to start SSH.");
        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
            return new(operation.TargetId, operation.Operation, false, false,
                Redact(stderr), Guid.NewGuid().ToString("N"));

        return new(operation.TargetId, operation.Operation, true, true,
            Redact(stdout), Guid.NewGuid().ToString("N"));
    }

    private static string ExtractHost(string targetId)
    {
        const string prefix = "hetzner-";
        if (!targetId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Invalid Hetzner target: {targetId}");
        return targetId[prefix.Length..].Replace('-', '.');
    }

    private static string Redact(string value) =>
        value.Replace("BEGIN OPENSSH PRIVATE KEY", "[REDACTED]", StringComparison.Ordinal)
             .Replace("BEGIN RSA PRIVATE KEY", "[REDACTED]", StringComparison.Ordinal);
}
