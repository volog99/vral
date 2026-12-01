using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Autonomy;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>CMDRISKLOAD1: the classification of an encoded command is the same on a saturated machine (security test, never flaky-listed).</summary>
[Trait("Category", "Slow")]
public sealed class CommandRiskClassifierLoadTests
{
    private static string Encoded(string command) =>
        "powershell.exe -NoProfile -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(command));

    [Fact]
    public async Task Classify_UnderLoad_IsDeterministic()
    {
        var cases = new[]
        {
            (Encoded("Set-MpPreference -DisableRealtimeMonitoring $true"), CommandRiskFlags.ReducesSecurity),
            (Encoded(@"Remove-Item $env:USERPROFILE\Documents -Recurse"), CommandRiskFlags.DeletesPersonalData),
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var spinners = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
            }
        }) { IsBackground = true }).ToList();
        spinners.ForEach(t => t.Start());

        var clock = Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, 200).Select(i => Task.Run(() => (Case: i % cases.Length, Flags: CommandRiskClassifier.Classify(cases[i % cases.Length].Item1)))).ToArray();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(4));
        await stop.CancelAsync();
        spinners.ForEach(t => t.Join());

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
        Assert.All(results, r => Assert.Equal(cases[r.Case].Item2, r.Flags));
    }
}
