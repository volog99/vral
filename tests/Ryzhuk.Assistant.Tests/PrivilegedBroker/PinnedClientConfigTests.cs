using System.Text.Json;
using Ryzhuk.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>BROKERSVC1A: the administrator-pinned client config is parsed strictly and every doubt reads as "no config" (fail closed).</summary>
public sealed class PinnedClientConfigTests : IDisposable
{
    private const string Thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
    private static readonly string DataRoot = Path.Combine(Path.GetTempPath(), "RyzhukData");
    private static readonly string InstallDir = Path.Combine(Path.GetTempPath(), "RyzhukApp");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "brokersvc1a-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static string Json(object? dataRoot = null, object? port = null, object? installDir = null, object? signer = null, bool omitPort = false) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["dataRoot"] = dataRoot ?? DataRoot,
            ["installDir"] = installDir ?? InstallDir,
            ["signerThumbprint"] = signer ?? Thumbprint,
        }.Concat(omitPort ? [] : [new KeyValuePair<string, object?>("port", port ?? 8802)]).ToDictionary());

    [Fact]
    public void ValidJson_IsParsed()
    {
        var config = PinnedClientConfig.Parse(Json());

        Assert.Equal(new PinnedClientConfig(DataRoot, 8802, InstallDir, Thumbprint), config);
    }

    public static TheoryData<string> InvalidJson() => new()
    {
        "",
        "{",
        "not json",
        "[]",
        "null",
        Json(omitPort: true),
        Json(port: 0),
        Json(port: 65536),
        Json(port: -1),
        Json(port: "8802"),
        Json(port: 8802.5),
        Json(dataRoot: "relative\\data"),
        Json(dataRoot: ""),
        Json(installDir: "app"),
        Json(dataRoot: DataRoot + "\0x"),
        Json(signer: ""),
        Json(signer: "not-hex!"),
        Json(signer: 42),
        "{\"dataRoot\":\"" + JsonEncodedText.Encode(DataRoot) + "\",\"dataRoot\":\"" + JsonEncodedText.Encode(DataRoot) + "\",\"port\":8802,\"installDir\":\"" + JsonEncodedText.Encode(InstallDir) + "\",\"signerThumbprint\":\"" + Thumbprint + "\"}",
        "{\"dataRoot\":\"" + new string('a', 70_000) + "\"}",
    };

    [Theory]
    [MemberData(nameof(InvalidJson))]
    public void InvalidJson_ParsesToNull(string json)
    {
        Assert.Null(PinnedClientConfig.Parse(json));
    }

    [Fact]
    public void Store_MissingFile_ReadsNull()
    {
        var store = new PinnedConfigFileStore(Path.Combine(_dir, "broker-client.json"), _ => true);

        Assert.Null(store.Read());
    }

    [Fact]
    public void Store_ValidFileInAnAdminOnlyFolder_IsRead()
    {
        var path = WriteConfig(Json());
        var store = new PinnedConfigFileStore(path, folder => folder == _dir);

        Assert.Equal(8802, store.Read()?.Port);
    }

    [Fact]
    public void Store_FolderAclWiderThanAdmins_ReadsNull()
    {
        var store = new PinnedConfigFileStore(WriteConfig(Json()), _ => false);

        Assert.Null(store.Read());
    }

    [Fact]
    public void Store_AclCheckThatThrows_ReadsNull()
    {
        var store = new PinnedConfigFileStore(WriteConfig(Json()), _ => throw new UnauthorizedAccessException());

        Assert.Null(store.Read());
    }

    [Fact]
    public void Store_MalformedFile_ReadsNull()
    {
        var store = new PinnedConfigFileStore(WriteConfig("{ broken"), _ => true);

        Assert.Null(store.Read());
    }

    [Fact]
    public void Store_PathIsADirectory_ReadsNull()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "broker-client.json"));
        var store = new PinnedConfigFileStore(Path.Combine(_dir, "broker-client.json"), _ => true);

        Assert.Null(store.Read());
    }

    private string WriteConfig(string json)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "broker-client.json");
        File.WriteAllText(path, json);
        return path;
    }
}
