using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>The hash of the content an owner approves (TRUST10B2): the zone check and the approve itself compare this value, so what was authorized is what runs.</summary>
public static class ContentHash
{
    public static string Sha256Hex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
