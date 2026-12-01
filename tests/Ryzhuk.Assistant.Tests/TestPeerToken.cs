using System.Security.Cryptography;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Scrive il file <c>ryzhuk_os_peer.token</c> nello stesso formato usato dal prodotto reale
/// (<see cref="Ryzhuk.Assistant.Core.RyzhukOs.RyzhukOsPeerTokenStore"/>): su Windows cifrato con
/// DPAPI (<c>ProtectedData.Protect</c>, nessuna entropia, <c>DataProtectionScope.CurrentUser</c>),
/// come fa Ryzhuk OS in Python; altrove testo semplice. Usato da tutti i test che simulano
/// Ryzhuk OS raggiungibile, cosi' da non dover duplicare la logica di piattaforma in ogni test.
/// </summary>
internal static class TestPeerToken
{
    public static void Write(string path, string token)
    {
        var plain = System.Text.Encoding.UTF8.GetBytes(token);

        if (OperatingSystem.IsWindows())
        {
            var protectedBytes = ProtectWindows(plain);
            File.WriteAllBytes(path, protectedBytes);
            return;
        }

        File.WriteAllText(path, token);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] plain) =>
        ProtectedData.Protect(plain, optionalEntropy: null, DataProtectionScope.CurrentUser);
}
