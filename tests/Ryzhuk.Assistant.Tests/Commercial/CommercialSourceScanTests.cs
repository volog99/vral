using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Tests.Architecture;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047b: the assistant never sends anything. The commercial code holds no HTTP, mail, socket or Telegram client; the scan strips real comments with the ARCH1 string-aware tokenizer (string contents are kept, so it errs towards reporting).</summary>
public sealed class CommercialSourceScanTests
{
    private static readonly Regex Outbound = new(
        @"\bHttpClient\b|\bHttpMessageHandler\b|\bIHttpClientFactory\b|\bSmtpClient\b|\bMailMessage\b|\bMailKit\b|\bMimeKit\b|System\s*\.\s*Net\s*\.\s*Http|System\s*\.\s*Net\s*\.\s*Mail|System\s*\.\s*Net\s*\.\s*Sockets"
        + @"|\bSocket\b|\bTcpClient\b|\bUdpClient\b|\bWebClient\b|\bWebRequest\b|Telegram|\bProcessStartInfo\b|\bProcess\s*\.\s*Start\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static string CommercialDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ryzhuk.Assistant.sln")) && !File.Exists(Path.Combine(dir.FullName, "Ryzhuk.Assistant.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("solution root not found"), "src", "Ryzhuk.Assistant.Core", "Commercial");
    }

    private static string[] Hits(string source) =>
        Outbound.Matches(ProcessStartSourceRuleTests.StripComments(source)).Select(m => m.Value).ToArray();

    [Fact]
    public void NoOutboundClients()
    {
        var core = CommercialDirectory();
        var endpoints = Path.Combine(core, "..", "..", "Ryzhuk.Assistant.Api", "Endpoints", "CommercialEndpoints.cs");
        var files = Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories).Append(endpoints).ToArray();

        Assert.True(files.Length >= 4 && File.Exists(endpoints), "the commercial sources were not found");
        foreach (var file in files)
        {
            Assert.True(Hits(File.ReadAllText(file)).Length == 0, $"{Path.GetFileName(file)} references an outbound client: {string.Join(", ", Hits(File.ReadAllText(file)))}");
        }
    }

    [Fact]
    public void The_scan_sees_a_planted_client_even_behind_a_string_that_looks_like_a_comment_and_ignores_real_comments()
    {
        Assert.NotEmpty(Hits("var u = \"http://x\"; var c = new System.Net.Http.HttpClient(); c.GetAsync(u);"));
        Assert.NotEmpty(Hits("using System.Net.Mail; var s = new SmtpClient();"));
        Assert.NotEmpty(Hits("class A { TelegramBotClient b; }"));
        Assert.Empty(Hits("// HttpClient SmtpClient Telegram\n/* MailMessage */ var ok = 1;"));
    }
}
