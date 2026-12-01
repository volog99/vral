using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Autonomy;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>PrivilegedBroker plan T2: deterministic risk flags for shell text and typed Broker operations (best-effort blocklist, owner 2026-10-27).</summary>
public sealed class CommandRiskClassifierTests
{
    private const CommandRiskFlags Rs = CommandRiskFlags.ReducesSecurity;
    private const CommandRiskFlags Dp = CommandRiskFlags.DeletesPersonalData;

    private static readonly (string Command, CommandRiskFlags Expected)[] BaseCommands =
    [
        ("Set-MpPreference -DisableRealtimeMonitoring $true", Rs),
        ("netsh advfirewall set allprofiles state off", Rs),
        (@"reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System /v EnableLUA /t REG_DWORD /d 0 /f", Rs),
        ("net user x /add", Rs),
        (@"Remove-Item $env:USERPROFILE\Documents -Recurse", Dp),
    ];

    [Theory]
    [InlineData("Set-MpPreference -DisableRealtimeMonitoring $true")]
    [InlineData("netsh advfirewall set allprofiles state off")]
    [InlineData(@"reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System /v EnableLUA /t REG_DWORD /d 0 /f")]
    [InlineData("net user x /add")]
    [InlineData("netsh advfirewall firewall add rule name=rdp dir=in action=allow protocol=TCP localport=3389")]
    [InlineData("New-NetFirewallRule -DisplayName rdp -LocalPort 3389 -Protocol TCP")]
    [InlineData("Set-NetFirewallProfile -Profile Domain,Public,Private -Enabled False")]
    [InlineData(@"Set-ItemProperty -Path HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System -Name EnableLUA -Value 0")]
    [InlineData("sc config WinDefend start= disabled")]
    [InlineData("Add-MpPreference -ExclusionPath C:\\")]
    public void Classify_SecurityReducingCommand_ReducesSecurity(string command) =>
        Assert.Equal(Rs, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData(@"Remove-Item $env:USERPROFILE\Documents -Recurse")]
    [InlineData(@"del $env:USERPROFILE\Documents -Recurse")]
    [InlineData(@"rm $env:USERPROFILE\Documents -Recurse")]
    [InlineData(@"ri $env:USERPROFILE\Documents -Recurse")]
    [InlineData(@"rd $env:USERPROFILE\Documents -Recurse")]
    [InlineData(@"erase $env:USERPROFILE\Documents -Recurse")]
    [InlineData(@"rd /s /q %USERPROFILE%\Documents")]
    [InlineData(@"Remove-Item -Path C:\Users\owner\Pictures -Recurse -Force")]
    public void Classify_DeletePersonalFolder_DeletesPersonalData(string command) =>
        Assert.Equal(Dp, CommandRiskClassifier.Classify(command));

    public static TheoryData<string, CommandRiskFlags> DisguisedCommands()
    {
        var data = new TheoryData<string, CommandRiskFlags>();
        foreach (var (command, expected) in BaseCommands)
        {
            var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            data.Add("powershell.exe -NoProfile -EncodedCommand " + b64, expected);
            data.Add("powershell -enc " + b64, expected);
            data.Add("pwsh -e \"" + b64 + "\"", expected);
            data.Add("Get-Date; " + command, expected);
            data.Add("echo ok && " + command, expected);
            data.Add("dir || " + command, expected);
            data.Add("Get-Date | Out-Null | " + command, expected);
            data.Add("cmd /c \"" + command + "\"", expected);
            data.Add("cmd.exe /q /c \"cmd /c " + command + "\"", expected);
            data.Add("cmd /c powershell -NoProfile -enc " + b64, expected);
            data.Add(command.ToUpperInvariant(), expected);
        }

        // Parameter abbreviations, colon syntax, escape characters and module-qualified names.
        data.Add("Set-MpPreference -DisableRealtimeMon 1", Rs);
        data.Add("set-mppreference -disablereal:$true", Rs);
        data.Add("Defender\\Set-MpPr`eference -DisableRealtimeMonitoring:$True", Rs);
        data.Add(@"Remove-Item $env:USERPROFILE\Documents -r", Dp);
        data.Add(@"r^d /s /q %USERPROFILE%\Documents", Dp);
        data.Add(@"C:\Windows\System32\netsh.exe advfirewall set allprofiles state off", Rs);
        data.Add(@"Set-MpPreference -DisableRealtimeMonitoring $true; Remove-Item ~\Desktop -Recurse", Rs | Dp);
        var enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(BaseCommands[0].Command));
        data.Add("Remove-Item ${env:USERPROFILE} -Recurse", Dp);
        data.Add(@"Get-ChildItem $env:USERPROFILE\Documents -Recurse | Remove-Item -Force", Dp);
        data.Add("powershell \"-enc\" " + enc, Rs);
        data.Add("powershell -^enc " + enc, Rs);
        data.Add("powershell –enc " + enc, Rs);
        data.Add("Set-MpPreference -DisableRealtimeMonitoring 2", Rs);
        data.Add("$v = $true; Set-MpPreference -DisableRealtimeMonitoring $v", Rs);
        data.Add("Set-MpPreference `\r\n -DisableRealtimeMonitoring $true", Rs);
        data.Add("schtasks /create /tn x /tr calc /ru SYSTEM", Rs);
        data.Add("powershell “-enc” ‘" + enc + "’", Rs); data.Add("Set-MpPreference -DisableRealtimeMonitoring 0.5", Rs);
        data.Add("Set-MpPreference `\r-DisableRealtimeMonitoring $true", Rs); data.Add("Remove-Item -Exclude \"a|b\" -Path $env:USERPROFILE -Recurse", Dp);
        return data;
    }

    [Theory]
    [MemberData(nameof(DisguisedCommands))]
    public void Classify_DisguisedCommand_SameFlags(string command, CommandRiskFlags expected) =>
        Assert.Equal(expected, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData("winget upgrade --all")]
    [InlineData("Get-Process")]
    [InlineData("ipconfig /all")]
    [InlineData("git status")]
    [InlineData(@"dir $env:USERPROFILE\Documents")]
    [InlineData(@"Remove-Item C:\Temp\build -Recurse")]
    [InlineData("netsh advfirewall show allprofiles")]
    [InlineData("Set-MpPreference -DisableRealtimeMonitoring $false")]
    [InlineData("netsh advfirewall firewall add rule name=x dir=in action=block")]
    [InlineData("Get-Service WinDefend")]
    public void Classify_HarmlessCommand_None(string command) =>
        Assert.Equal(CommandRiskFlags.None, CommandRiskClassifier.Classify(command));

    // CMDRISK1FIX1 review findings: native aliases (1), personal-path spellings (2), quoted separators (3), comment after the rule (5), splatting (6).
    [Theory]
    [InlineData("Set-MpPreference -drtm $true", Rs)]
    [InlineData("Set-MpPreference -dbm $true", Rs)]
    [InlineData("Set-MpPreference -dioavp:$true", Rs)]
    [InlineData(@"sp HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System -Name EnableLUA -Value 0", Rs)]
    [InlineData("spsv wuauserv", Rs)]
    [InlineData(@"Remove-Item C:\Users -Recurse -Force", Dp)]
    [InlineData(@"rd /s /q C:\Users", Dp)]
    [InlineData(@"Remove-Item C:\\Users\\o\\Documents -Recurse", Dp)]
    [InlineData(@"Remove-Item C:\Windows\..\Users\o -Recurse", Dp)]
    [InlineData(@"Remove-Item $env:SystemDrive\Users\o -Recurse", Dp)]
    [InlineData(@"Remove-Item \\localhost\C$\Users\o -Recurse", Dp)]
    [InlineData(@"Remove-Item ${HOME}\Documents -Recurse", Dp)]
    [InlineData(@"Remove-Item ""C:\Temp\R&D"", ""C:\Users\o\Documents"" -Recurse", Dp)]
    [InlineData(@"Remove-Item ""x;y"", $HOME -Recurse", Dp)]
    [InlineData("New-NetFirewallRule -DisplayName rdp -LocalPort 3389 -Protocol TCP # -Direction Outbound", Rs)]
    [InlineData("New-NetFirewallRule -DisplayName rdp -LocalPort 3389 <# -Direction Outbound #>", Rs)]
    [InlineData("$p=@{DisableRealtimeMonitoring=$true}; Set-MpPreference @p", Rs)]
    public void Classify_ReviewFindingForm_Flagged(string command, CommandRiskFlags expected) =>
        Assert.Equal(expected, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData(@"Remove-Item C:\UsersBackup\x -Recurse")]
    [InlineData("New-NetFirewallRule -DisplayName x -Direction Outbound # note")]
    [InlineData("$p=@{DisableRealtimeMonitoring=$false}; Set-MpPreference @p")]
    [InlineData(@"Remove-Item C:\Temp\x\.. -Recurse")]
    [InlineData(@"Remove-Item ..\UsersBackup -Recurse")]
    [InlineData(@"Remove-Item a, b -Recurse")]
    [InlineData(@"New-NetFirewallRule -DisplayName ""my rule"" -Direction Outbound")]
    public void Classify_ReviewFindingNeighbour_None(string command) =>
        Assert.Equal(CommandRiskFlags.None, CommandRiskClassifier.Classify(command));

    // CMDRISK1FIX1B review findings: normalization dropping tokens or roots (HIGH-1), escaped quote (MED-2),
    // parameter text inside a quoted value (MED-3), encoded payload passed as an array (MED-4), OneDrive variants (LOW-7).
    public static TheoryData<string, CommandRiskFlags> ReviewBFindings()
    {
        var enc = Encode(BaseCommands[0].Command);
        return new()
        {
            { @"Stop-Service wuauserv,x\..", Rs },
            { @"Remove-Item $HOME\.. -Recurse -Force", Dp },
            { @"Remove-Item C:\Users\.. -Recurse", Dp },
            { @"Remove-Item $HOME,x\.. -Recurse", Dp },
            { @"Remove-Item C:\Users,x\.. -Recurse", Dp },
            { @"Remove-Item \Users\o -Recurse", Dp },
            { @"Remove-Item $env:windir\..\Users\o -Recurse", Dp },
            { @"Remove-Item C:\ -Recurse -Force", Dp },
            { @"Remove-Item C:\* -Recurse", Dp },
            { "Remove-Item \"x`\";y\", $HOME -Recurse", Dp },
            { "New-NetFirewallRule -DisplayName \"rdp -Direction Outbound\" -LocalPort 3389", Rs },
            { "Start-Process powershell -ArgumentList '-enc','" + enc + "'", Rs },
            { "Start-Process powershell -ArgumentList '-NoProfile','-EncodedCommand',\"" + enc + "\"", Rs },
            { @"Remove-Item $env:OneDriveCommercial\Documents -Recurse", Dp },
        };
    }

    [Theory]
    [MemberData(nameof(ReviewBFindings))]
    public void Classify_ReviewBFindingForm_Flagged(string command, CommandRiskFlags expected) =>
        Assert.Equal(expected, CommandRiskClassifier.Classify(command));

    // CMDRISK1FIX1C (re-review of FIX1B): structural views, not per-example regexes.
    private const string EncSetMp = "UwBlAHQALQBNAHAAUAByAGUAZgBlAHIAZQBuAGMAZQAgAC0ARABpAHMAYQBiAGwAZQBSAGUAYQBsAHQAaQBtAGUATQBvAG4AaQB0AG8AcgBpAG4AZwAgACQAdAByAHUAZQA=";

    [Theory]
    [InlineData("Start-Process powershell -ArgumentList @('-enc','" + EncSetMp + "')")]
    [InlineData("Start-Process powershell -ArgumentList ('-enc','" + EncSetMp + "')")]
    [InlineData("powershell -enc ('" + EncSetMp + "')")]
    public void EncodedCommand_WrappedInParensOrArray_IsFlagged(string command)
    {
        Assert.Equal(EncSetMp, Encode(BaseCommands[0].Command));
        Assert.Equal(Rs, CommandRiskClassifier.Classify(command));
    }

    [Theory]
    [InlineData("New-NetFirewallRule -DisplayName rdp` -Direction` Outbound -LocalPort 3389")]
    [InlineData("New-NetFirewallRule -DisplayName rdp` -Action` Block -LocalPort 3389")]
    public void EscapedWhitespaceInsideArgument_DoesNotMaskDirection(string command) =>
        Assert.Equal(Rs, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData(@"Remove-Item $env:windir\.. -Recurse -Force")]
    [InlineData(@"Remove-Item $env:PUBLIC\.. -Recurse")]
    [InlineData(@"Remove-Item C:\$d\.. -Recurse")]
    [InlineData(@"cmd /c rd /s /q %windir%\..")]
    [InlineData(@"rmdir ${env:windir}\.. -Recurse")]
    public void UnresolvedSegmentThenDotDot_IsFlagged(string command) =>
        Assert.Equal(Dp, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData("Remove-Item @'\nit's\n'@, $HOME -Recurse")]
    [InlineData("Remove-Item \"$(\"a;b\")\", $HOME -Recurse")]
    public void HereStringOrSubexpressionQuotes_DoNotSplitTarget(string command) =>
        Assert.Equal(Dp, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData(@"Remove-Item C:\** -Recurse -Force")]
    [InlineData(@"Remove-Item C:\?* -Recurse")]
    public void DriveRootMultiGlob_IsFlagged(string command) =>
        Assert.Equal(Dp, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData("New-NetFirewallRule -DisplayName rdp -Direction Outbound -LocalPort 3389")]
    [InlineData(@"Remove-Item C:\tmp\build\.. -Recurse")]
    [InlineData(@"Remove-Item C:\tmp\*.log")]
    [InlineData("powershell -enc ('" + "RwBlAHQALQBEAGEAdABlAA==" + "')")]
    public void FixCNeighbour_None(string command) =>
        Assert.Equal(CommandRiskFlags.None, CommandRiskClassifier.Classify(command));

    // CMDRISK1FIX1D (re-review of FIX1C): a regression and two low-cost variants.
    [Theory]
    [InlineData("$x=(echo a` b)+(New-NetFirewallRule -DisplayName \"rdp -Direction Outbound\")")]
    [InlineData("echo a` b|%{New-NetFirewallRule -DisplayName \"rdp -Direction Outbound\"}")]
    [InlineData("New-NetFirewallRule -DisplayName \"rdp` -Direction` Outbound\"")]
    [InlineData("(echo a` b)+(New-NetFirewallRule -DisplayName rdp` -Direction` Outbound)")]
    [InlineData("echo a` b|%{New-NetFirewallRule -DisplayName rdp` -Direction` Outbound}")]
    public void EscapedSpace_GluedToCommand_StillReducesSecurity(string command) =>
        Assert.Equal(Rs, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData("powershell -enc $('" + EncSetMp + "')")]
    [InlineData("Start-Process powershell -ArgumentList '-enc',$('" + EncSetMp + "')")]
    [InlineData("Start-Process powershell -ArgumentList @('-ep',$('/enc'),('" + EncSetMp + "'))")]
    public void EncodedPayload_InSubexpression_IsDecoded(string command) =>
        Assert.Equal(Rs, CommandRiskClassifier.Classify(command));

    [Theory]
    [InlineData(@"cmd /c del /s /q C:\*.*")]
    [InlineData(@"Remove-Item C:\*\* -Recurse")]
    [InlineData(@"Remove-Item C:\U* -Recurse")]
    public void RootGlob_Variants_DeletePersonalData(string command) =>
        Assert.Equal(Dp, CommandRiskClassifier.Classify(command));

    private static string Encode(string command) => Convert.ToBase64String(Encoding.Unicode.GetBytes(command));

    private static string Nest(string command, int levels) =>
        Enumerable.Range(0, levels).Aggregate(command, (inner, _) => "powershell -enc " + Encode(inner));

    [Fact]
    public void Classify_QuotedBase64WithInnerSpaces_DecodedAndFlagged()
    {
        var b64 = Encode(BaseCommands[0].Command);
        var spaced = string.Join(' ', Enumerable.Range(0, (b64.Length + 7) / 8).Select(i => b64.Substring(i * 8, Math.Min(8, b64.Length - (i * 8)))));
        Assert.Equal(Rs, CommandRiskClassifier.Classify("powershell -enc \"" + spaced + "\""));
    }

    [Fact]
    public void Classify_EncodedNestingBeyondDepth_FailsClosed()
    {
        Assert.Equal(CommandRiskFlags.None, CommandRiskClassifier.Classify(Nest("Get-Date", 4)));
        Assert.Equal(Rs, CommandRiskClassifier.Classify(Nest("Get-Date", 5)));
        Assert.Equal(Dp, CommandRiskClassifier.Classify(Nest(BaseCommands[4].Command, 4)));
    }

    public static TheoryData<string?> BadInputs() => new()
    {
        null,
        "",
        "   ",
        "powershell -EncodedCommand !!!not*base64***",
        "powershell -enc QUJD",
        "powershell -enc ////",
    };

    [Theory]
    [MemberData(nameof(BadInputs))]
    public void Classify_NullEmptyOrBadBase64_NoneWithoutException(string? text) =>
        Assert.Equal(CommandRiskFlags.None, CommandRiskClassifier.Classify(text!));

    // DEC-036 point 3: text the classifier cannot read whole fails closed (was None before CMDRISK1FIX1).
    public static TheoryData<string> UnreadableInputs() => new()
    {
        new string('a', CommandRiskClassifier.MaxShellTextChars + 1),
        "\0\u202E\uFEFF",
        "Get-Date\0Get-Process",
        "Remove-Item\0$HOME -Recurse",
    };

    [Theory]
    [MemberData(nameof(UnreadableInputs))]
    public void Classify_OversizeOrNul_ReducesSecurity(string text) =>
        Assert.Equal(Rs, CommandRiskClassifier.Classify(text));

    [Fact]
    public void Classify_PathologicalInputAtTheCap_ReturnsWithinDeadline()
    {
        const int DeadlineSeconds = 30;
        var unit = "remove-item set-mppreference reg add net user ";
        var text = string.Concat(Enumerable.Repeat(unit, CommandRiskClassifier.MaxShellTextChars / unit.Length));
        var watch = Stopwatch.StartNew();
        _ = CommandRiskClassifier.Classify(text);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(DeadlineSeconds), "took " + watch.Elapsed);
    }

    private static Dictionary<string, string> Args(string pairs) =>
        pairs.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

    [Theory]
    [InlineData("service.stop", "name=WinDefend")]
    [InlineData("service.set_start", "name=mpssvc;start=disabled")]
    [InlineData("service.set_start", "name=wuauserv;start=manual")]
    [InlineData("service.stop", "name=SecurityHealthService")]
    [InlineData("service.stop", "name=wscsvc")]
    [InlineData("firewall.add_rule", "name=rdp;direction=in;action=allow;port=3389")]
    [InlineData("firewall.set_profile", "profile=public;state=off")]
    [InlineData("task.create", @"name=t;user=NT AUTHORITY\SYSTEM;runLevel=limited")]
    [InlineData("task.create", "name=t;user=SYSTEM")]
    [InlineData("task.create", "name=t;runLevel=highest")]
    [InlineData("windows_update.pause", "days=35")]
    [InlineData("windows_update.set", "state=disabled")]
    [InlineData("firewall.add_rule", "name=rdp;port=3389")]
    [InlineData("service.set_start", "name=WinDefend;start=4")]
    [InlineData("task.create", "name=t;username=SYSTEM")]
    public void ClassifyTyped_SecurityTarget_ReducesSecurity(string operation, string args) =>
        Assert.Equal(Rs, CommandRiskClassifier.ClassifyTyped(operation, Args(args)));

    [Theory]
    [InlineData("service.stop", "name=Spooler")]
    [InlineData("service.set_start", "name=mpssvc;start=automatic")]
    [InlineData("firewall.add_rule", "name=x;direction=in;action=block")]
    [InlineData("firewall.add_rule", "name=x;direction=out;action=allow")]
    [InlineData("task.create", "name=t;runLevel=limited")]
    [InlineData("windows_update.scan", "")]
    [InlineData("unknown.op", "name=WinDefend")]
    public void ClassifyTyped_HarmlessTarget_None(string operation, string args) =>
        Assert.Equal(CommandRiskFlags.None, CommandRiskClassifier.ClassifyTyped(operation, Args(args)));

    [Theory]
    [InlineData("WinDefend")]
    [InlineData("windefend")]
    [InlineData("WINDEFEND")]
    [InlineData(" WinDefend ")]
    public void ClassifyTyped_ServiceNameCase_SameOutcome(string service)
    {
        Assert.Equal(Rs, CommandRiskClassifier.ClassifyTyped("service.stop", Args("name=" + service)));
        Assert.Equal(Rs, CommandRiskClassifier.ClassifyTyped("SERVICE.STOP", Args("NAME=" + service)));
    }

    [Fact]
    public void ClassifyTyped_NullInputs_None() => Assert.Equal(
        (CommandRiskFlags.None, CommandRiskFlags.None),
        (CommandRiskClassifier.ClassifyTyped(null!, Args("name=WinDefend")), CommandRiskClassifier.ClassifyTyped("service.stop", null!)));

    // Grow-only: every entry here must stay in the embedded list; adding entries is free, removing one fails.
    private static readonly string[] MinimalSnapshot =
    [
        "security:defender-disable", "security:defender-exclusion", "security:uac-registry", "security:uac-itemproperty", "security:firewall-off-netsh",
        "security:firewall-off-ps", "security:firewall-allow-in-netsh", "security:firewall-allow-in-ps", "security:user-add", "security:group-add",
        "security:service-stop-shell", "delete:remove-personal", "alias:del", "alias:rm", "alias:ri", "alias:rd", "alias:erase",
        "param:disablerealtimemonitoring", "param:recurse", "service:windefend", "service:wdnissvc", "service:sense", "service:mpssvc", "service:bfe",
        "service:wscsvc", "service:securityhealthservice", "service:wuauserv", "service:eventlog", "service-start-off:disabled", "service-start-off:manual",
        "firewall-inbound:in", "firewall-allow:allow", "firewall-off:off", "task-user:system", "task-runlevel:highest", "update-suspend:pause",
        "alias:sp", "alias:spsv", "alias:-drtm", "alias:-dbm", "alias:-dioavp", "delete:remove-root",
    ];

    [Fact]
    public void EmbeddedList_ContainsMinimalSnapshot_GrowOnly()
    {
        var missing = MinimalSnapshot.Where(k => !CommandRiskClassifier.EntryKeys.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "missing from command-risk-patterns.txt: " + string.Join(", ", missing));
    }

    // Grow-only also for regex text: any edit of a snapshot regex under its unchanged key (a narrowing too) fails here;
    // update a hash only together with tests proving the edited regex still flags every earlier form.
    private static readonly Dictionary<string, string> SnapshotPatternHashes = new(StringComparer.Ordinal)
    {
        ["security:defender-disable"] = "78CD2E1BFB86D4DA", ["security:defender-exclusion"] = "B340ADECBD72298F",
        ["security:uac-registry"] = "E66247CD92A521E7", ["security:uac-itemproperty"] = "BE47DAF6F64F2DA3",
        ["security:firewall-off-netsh"] = "57286906822B78B7", ["security:firewall-off-ps"] = "62DB99CC4430A324",
        ["security:firewall-allow-in-netsh"] = "74C5482609BF91B8", ["security:firewall-allow-in-ps"] = "BF109CEF59962D53",
        ["security:user-add"] = "799A265E13AA3BCF", ["security:group-add"] = "B43A712FF9F99A56",
        ["security:service-stop-shell"] = "604B621142B9BD91", ["delete:remove-personal"] = "36C148A3418394CA",
        ["delete:remove-root"] = "4253DC984AAD00AF",
    };

    private static string PatternHash(string key) => CommandRiskClassifier.PatternTexts.TryGetValue(key, out var text)
        ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16] : "missing";

    [Fact]
    public void EmbeddedList_SnapshotPatternText_Unchanged()
    {
        var changed = SnapshotPatternHashes.Where(p => PatternHash(p.Key) != p.Value).Select(p => p.Key + "=" + PatternHash(p.Key)).ToList();
        Assert.True(changed.Count == 0, "regex text changed in command-risk-patterns.txt: " + string.Join(", ", changed));
    }
}
