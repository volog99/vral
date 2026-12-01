using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-007 / T-060: development-cycle contract types (work order fields, evidence 1.1, structured failure, development result 1.1).</summary>
public sealed class DevelopmentContractTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static WorkOrderDevelopmentFields ValidFields() => new()
    {
        Repository = "ryzhuk-assistant",
        AllowedPaths = ["src/**", "tests/Ryzhuk.Assistant.Tests/*.cs"],
        ForbiddenPaths = [".git/**", "scripts/verify.ps1"],
        RequiredChecks = ["dotnet-build", "dotnet-test"],
    };

    private static EvidenceReference ValidEvidence() => new()
    {
        Id = "ev-1",
        Kind = EvidenceKinds.Test,
        Ref = "artifacts/test-run.trx",
        SchemaVersion = ContractVersion.EvidenceReferenceVersion,
        Summary = "all green",
        Sha256 = Sha,
        SizeBytes = 2048,
        Producer = "command-broker",
        CreatedAt = new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero),
        Rationale = "required check dotnet-test",
    };

    private static StructuredFailure ValidFailure() => new()
    {
        Code = "check_failed",
        Message = "dotnet-test exited with code 1",
        Retryable = true,
        Impact = "no delivery",
        Details = new Dictionary<string, string> { ["check_id"] = "dotnet-test" },
        Log = ValidEvidence() with { Kind = EvidenceKinds.Log },
        ReproductionSteps = ["run dotnet-test"],
        Attempts = 2,
        ProposedSolution = "fix the failing test",
        Status = FailureStatus.Recurring,
    };

    private static DevelopmentResult ValidResult() => new()
    {
        WorkOrderId = "wo-1",
        Status = DevelopmentResultStatus.AwaitingApproval,
        Summary = "ready for review",
        Evidence = [ValidEvidence()],
        FilesTouched = ["src/Foo.cs"],
    };

    private static T RoundTrip<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, RyzhukJson.Options);
        return JsonSerializer.Deserialize<T>(json, RyzhukJson.Options)!;
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, RyzhukJson.Options);

    [Fact]
    public void ContractVersion_ExposesDevelopmentContractIdsAndVersions()
    {
        Assert.Equal("ryzhuk.development.result", ContractVersion.DevelopmentResultType);
        Assert.Equal("1.1", ContractVersion.DevelopmentResultVersion);
        Assert.Equal("rz.data.evidence_reference", ContractVersion.EvidenceReferenceType);
        Assert.Equal("1.1", ContractVersion.EvidenceReferenceVersion);
        Assert.Equal("rz.data.structured_failure", ContractVersion.StructuredFailureType);
        Assert.Equal("1.0", ContractVersion.StructuredFailureVersion);
        Assert.Equal("rz.data.work_order", ContractVersion.WorkOrderType);
    }

    [Fact]
    public void WorkOrderFields_RoundTripWithSnakeCaseNames()
    {
        var fields = ValidFields();
        var node = JsonNode.Parse(Json(fields))!.AsObject();

        Assert.Equal(["repository", "allowed_paths", "forbidden_paths", "required_checks"], node.Select(p => p.Key));
        Assert.Equal(Json(fields), Json(RoundTrip(fields)));
        Assert.Empty(fields.Validate());
    }

    [Fact]
    public void EvidenceReference_RoundTripWithSnakeCaseNames()
    {
        var evidence = ValidEvidence();
        var node = JsonNode.Parse(Json(evidence))!.AsObject();

        foreach (var name in new[] { "id", "kind", "ref", "label", "summary", "schema_version", "sha256", "size_bytes", "producer", "created_at", "rationale" })
        {
            Assert.True(node.ContainsKey(name), name);
        }

        Assert.Equal("1.1", (string?)node["schema_version"]);
        Assert.Equal(Json(evidence), Json(RoundTrip(evidence)));
        Assert.Empty(evidence.Validate());
    }

    [Fact]
    public void EvidenceReference_Existing10JsonStillDeserializesUnchanged()
    {
        const string v10 = """{"id":"e1","kind":"note","ref":"docs/a.md","label":"observed","summary":"s","schema_version":"1.0"}""";

        var evidence = JsonSerializer.Deserialize<EvidenceReference>(v10, RyzhukJson.Options)!;

        Assert.Equal("1.0", evidence.SchemaVersion);
        Assert.Equal("note", evidence.Kind);
        Assert.Equal("docs/a.md", evidence.Ref);
        Assert.Null(evidence.Sha256);
        Assert.Null(evidence.SizeBytes);
        Assert.Null(evidence.CreatedAt);
        Assert.Empty(evidence.Validate()); // free-text kind is legal in 1.0
        Assert.Equal(v10, Json(evidence)); // no 1.1 member leaks into a 1.0 document
    }

    [Fact]
    public void EvidenceReference_OmittedSchemaVersionIsTreatedAs10()
    {
        const string legacy = """{"id":"e1","kind":"note","ref":"docs/a.md"}""";

        var evidence = JsonSerializer.Deserialize<EvidenceReference>(legacy, RyzhukJson.Options)!;

        Assert.Equal("1.0", evidence.SchemaVersion);
        Assert.Empty(evidence.Validate()); // legacy free-text kind "note" is valid under 1.0
        Assert.Equal("1.0", (string?)JsonNode.Parse(Json(evidence))!["schema_version"]);
    }

    [Fact]
    public void EvidenceReference_11RejectsUnknownKindAndBadHashSizeAndNonUtcTime()
    {
        Assert.Contains((ValidEvidence() with { Kind = "note" }).Validate(), e => e.StartsWith("kind:"));
        Assert.Contains((ValidEvidence() with { Sha256 = Sha.ToUpperInvariant() }).Validate(), e => e.StartsWith("sha256:"));
        Assert.Contains((ValidEvidence() with { Sha256 = "abc" }).Validate(), e => e.StartsWith("sha256:"));
        Assert.Contains((ValidEvidence() with { SizeBytes = -1 }).Validate(), e => e.StartsWith("size_bytes:"));
        Assert.Contains((ValidEvidence() with { CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)) }).Validate(), e => e.StartsWith("created_at:"));
        Assert.Contains((ValidEvidence() with { SchemaVersion = "2.0" }).Validate(), e => e.StartsWith("schema_version:"));
        Assert.Contains((ValidEvidence() with { Ref = new string('a', DevelopmentContractLimits.MaxEntryLength + 1) }).Validate(), e => e.StartsWith("ref:"));
    }

    [Fact]
    public void StructuredFailure_RoundTripWithSnakeCaseNames()
    {
        var failure = ValidFailure();
        var node = JsonNode.Parse(Json(failure))!.AsObject();

        foreach (var name in new[] { "schema_version", "code", "message", "retryable", "impact", "details", "log", "reproduction_steps", "attempts", "proposed_solution", "status" })
        {
            Assert.True(node.ContainsKey(name), name);
        }

        Assert.Equal("recurring", (string?)node["status"]);
        Assert.Equal("1.0", (string?)node["schema_version"]);
        Assert.Equal(Json(failure), Json(RoundTrip(failure)));
        Assert.Empty(failure.Validate());
    }

    [Fact]
    public void StructuredFailure_MessageAndDetailsAreBounded()
    {
        var tooLong = new string('x', DevelopmentContractLimits.MaxMessageLength + 1);

        Assert.Contains((ValidFailure() with { Message = tooLong }).Validate(), e => e.StartsWith("message:"));
        Assert.Contains((ValidFailure() with { Message = " " }).Validate(), e => e.StartsWith("message:"));
        Assert.Contains((ValidFailure() with { Impact = tooLong }).Validate(), e => e.StartsWith("impact:"));

        var manyDetails = Enumerable.Range(0, DevelopmentContractLimits.MaxDetailsEntries + 1).ToDictionary(i => "k" + i, _ => "v");
        Assert.Contains((ValidFailure() with { Details = manyDetails }).Validate(), e => e.StartsWith("details:"));

        var longValue = new Dictionary<string, string> { ["k"] = new string('v', DevelopmentContractLimits.MaxDetailValueLength + 1) };
        Assert.Contains((ValidFailure() with { Details = longValue }).Validate(), e => e.StartsWith("details.k:"));

        var badKey = new Dictionary<string, string> { ["Bad Key"] = "v" };
        Assert.Contains((ValidFailure() with { Details = badKey }).Validate(), e => e.StartsWith("details:"));

        Assert.Contains((ValidFailure() with { Code = "Check Failed" }).Validate(), e => e.StartsWith("code:"));
        Assert.Contains((ValidFailure() with { Attempts = -1 }).Validate(), e => e.StartsWith("attempts:"));
        Assert.Contains((ValidFailure() with { ReproductionSteps = Enumerable.Repeat("s", DevelopmentContractLimits.MaxReproductionSteps + 1).ToList() }).Validate(), e => e.StartsWith("reproduction_steps:"));
        Assert.Contains((ValidFailure() with { Log = ValidEvidence() with { Kind = "bogus" } }).Validate(), e => e.StartsWith("log.kind:"));
    }

    [Fact]
    public void StructuredFailure_ValidationErrorsNeverEchoValues()
    {
        const string secret = "fake-marker-must-not-leak";
        var failure = ValidFailure() with
        {
            Code = secret,
            Details = new Dictionary<string, string> { [secret] = "v" },
            ReproductionSteps = [secret + new string('x', DevelopmentContractLimits.MaxEntryLength)],
        };

        var errors = failure.Validate();

        Assert.NotEmpty(errors);
        Assert.DoesNotContain(errors, e => e.Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public void StructuredFailure_HasNoExceptionBasedFactory()
    {
        var methods = typeof(StructuredFailure).GetMethods()
            .Where(m => m.GetParameters().Any(p => typeof(Exception).IsAssignableFrom(p.ParameterType)));

        Assert.Empty(methods);
    }

    [Fact]
    public void DevelopmentResult_RoundTripAwaitingApprovalSerializesSnakeCase()
    {
        var result = ValidResult();
        var node = JsonNode.Parse(Json(result))!.AsObject();

        Assert.Equal("awaiting_approval", (string?)node["status"]);
        Assert.Equal("1.1", (string?)node["schema_version"]);
        Assert.Equal("wo-1", (string?)node["work_order_id"]);
        Assert.Single(node["evidence"]!.AsArray());
        Assert.Single(node["files_touched"]!.AsArray());
        Assert.False(node.ContainsKey("failure"));
        Assert.Equal(Json(result), Json(RoundTrip(result)));
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void DevelopmentResult_FailedRequiresFailureAndRoundTripsWithOne()
    {
        var withoutFailure = ValidResult() with { Status = DevelopmentResultStatus.Failed };
        Assert.Contains(withoutFailure.Validate(), e => e.StartsWith("failure:"));

        var failed = withoutFailure with { Failure = ValidFailure() };
        Assert.Empty(failed.Validate());
        Assert.Equal(Json(failed), Json(RoundTrip(failed)));
        Assert.Equal("failed", (string?)JsonNode.Parse(Json(failed))!["status"]);
    }

    [Fact]
    public void DevelopmentResult_ValidationReachesNestedEvidenceFailureAndPaths()
    {
        var result = ValidResult() with
        {
            Evidence = [ValidEvidence() with { Sha256 = "nope" }],
            FilesTouched = ["../escape.txt"],
            Status = DevelopmentResultStatus.Failed,
            Failure = ValidFailure() with { Message = "" },
        };

        var errors = result.Validate();

        Assert.Contains(errors, e => e.StartsWith("evidence[0].sha256:"));
        Assert.Contains(errors, e => e.StartsWith("files_touched[0]:"));
        Assert.Contains(errors, e => e.StartsWith("failure.message:"));

        var tooMany = ValidResult() with { Evidence = Enumerable.Range(0, DevelopmentContractLimits.MaxEvidenceEntries + 1).Select(_ => ValidEvidence()).ToList() };
        Assert.Contains(tooMany.Validate(), e => e.StartsWith("evidence:"));
    }

    [Fact]
    public void DevelopmentResult_UnknownStatusStringIsRejectedOnDeserialize()
    {
        const string json = """{"work_order_id":"wo-1","status":"merged"}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DevelopmentResult>(json, RyzhukJson.Options));
    }

    [Theory]
    [InlineData("""{"work_order_id":"wo-1","status":0}""")]
    [InlineData("""{"work_order_id":"wo-1","status":"0"}""")]
    public void DevelopmentResult_IntegerStatusIsRejectedOnDeserialize(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DevelopmentResult>(json, RyzhukJson.Options));
    }

    [Fact]
    public void StructuredFailure_IntegerStatusIsRejectedOnDeserialize()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<StructuredFailure>(
            """{"code":"check_failed","message":"m","status":1}""", RyzhukJson.Options));
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("\\windows\\system32")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("c:/temp/x")]
    [InlineData("C:relative")]
    [InlineData("\\\\server\\share\\x")]
    [InlineData("//server/share/x")]
    [InlineData("..")]
    [InlineData("../x")]
    [InlineData("src/../../x")]
    [InlineData("src\\..\\..\\x")]
    [InlineData("src/.. /x")]
    [InlineData("file.txt:stream")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("")]
    [InlineData("a//b")]
    [InlineData("a\\\\b")]
    [InlineData("a//")]
    [InlineData("./x")]
    [InlineData("a/./b")]
    [InlineData("src. ")]
    [InlineData("src.")]
    [InlineData("a ./b")]
    [InlineData(".. .")]
    [InlineData("...")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("aux.txt")]
    [InlineData("com1")]
    [InlineData("src/LPT9.log")]
    [InlineData("COM¹")]
    [InlineData("lpt².txt")]
    [InlineData("con .txt")]
    [InlineData("a‮b")]
    [InlineData("a​b")]
    [InlineData("{.,x}./y")]
    [InlineData("{..,x}/y")]
    [InlineData("[.][.]/y")]
    [InlineData("!x")]
    [InlineData("src/x}")]
    public void Paths_UnsafeEntriesAreRejected(string path)
    {
        Assert.False(DevelopmentContractValidator.IsSafeRelativePath(path));
        Assert.Contains((ValidFields() with { AllowedPaths = [path] }).Validate(), e => e.StartsWith("allowed_paths[0]:"));
        Assert.Contains((ValidFields() with { ForbiddenPaths = [path] }).Validate(), e => e.StartsWith("forbidden_paths[0]:"));
        Assert.Contains((ValidResult() with { FilesTouched = [path] }).Validate(), e => e.StartsWith("files_touched[0]:"));
    }

    [Theory]
    [InlineData("src/Foo.cs")]
    [InlineData("src/**")]
    [InlineData("docs/a..b.md")]
    [InlineData("tests/Ryzhuk.Assistant.Tests/")]
    [InlineData(".gitignore")]
    [InlineData("docs/*.md")]
    [InlineData("src/a.b/c")]
    [InlineData("src/a?.cs")]
    [InlineData("console/x.txt")]
    [InlineData("com10/x")]
    public void Paths_RelativeEntriesAreAccepted(string path)
    {
        Assert.True(DevelopmentContractValidator.IsSafeRelativePath(path));
    }

    [Fact]
    public void Paths_ListsAreBounded()
    {
        var tooMany = Enumerable.Repeat("src/a.cs", DevelopmentContractLimits.MaxListEntries + 1).ToList();
        var atLimit = Enumerable.Repeat("src/a.cs", DevelopmentContractLimits.MaxListEntries).ToList();
        var tooLong = new string('a', DevelopmentContractLimits.MaxEntryLength + 1);
        var longestOk = new string('a', DevelopmentContractLimits.MaxEntryLength);

        Assert.Contains((ValidFields() with { AllowedPaths = tooMany }).Validate(), e => e.StartsWith("allowed_paths:"));
        Assert.Contains((ValidFields() with { ForbiddenPaths = tooMany }).Validate(), e => e.StartsWith("forbidden_paths:"));
        Assert.Contains((ValidFields() with { RequiredChecks = tooMany.Select((_, i) => "c" + i).ToList() }).Validate(), e => e.StartsWith("required_checks:"));
        Assert.Contains((ValidFields() with { AllowedPaths = [tooLong] }).Validate(), e => e.StartsWith("allowed_paths[0]:"));
        Assert.Empty((ValidFields() with { AllowedPaths = atLimit }).Validate());
        Assert.Empty((ValidFields() with { AllowedPaths = [longestOk] }).Validate());
    }

    [Theory]
    [InlineData("dotnet test")]
    [InlineData("dotnet-test; rm -rf /")]
    [InlineData("a && b")]
    [InlineData("$(whoami)")]
    [InlineData("Dotnet-Test")]
    [InlineData("")]
    [InlineData("-leading-dash")]
    public void RequiredChecks_ShellStringsAreRejected(string check)
    {
        Assert.Contains((ValidFields() with { RequiredChecks = [check] }).Validate(), e => e.StartsWith("required_checks[0]:"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../repo")]
    [InlineData("repo name")]
    [InlineData("C:\\repo")]
    [InlineData("-repo")]
    public void Repository_InvalidIdIsRejected(string repository)
    {
        Assert.Contains((ValidFields() with { Repository = repository }).Validate(), e => e.StartsWith("repository:"));
    }

    [Fact]
    public void WorkOrderFields_MissingRequiredRepositoryFailsDeserialization()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<WorkOrderDevelopmentFields>("""{"allowed_paths":[]}""", RyzhukJson.Options));
    }

    [Fact]
    public void WorkOrderFields_NullListsFromJsonAreReportedNotThrown()
    {
        var fields = JsonSerializer.Deserialize<WorkOrderDevelopmentFields>(
            """{"repository":"r","allowed_paths":null,"forbidden_paths":[null],"required_checks":null}""", RyzhukJson.Options)!;

        var errors = fields.Validate();

        Assert.Contains(errors, e => e.StartsWith("allowed_paths:"));
        Assert.Contains(errors, e => e.StartsWith("forbidden_paths[0]:"));
        Assert.Contains(errors, e => e.StartsWith("required_checks:"));
    }
}
