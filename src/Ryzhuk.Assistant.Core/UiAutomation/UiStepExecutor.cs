using Ryzhuk.Assistant.Core.Autonomy;

namespace Ryzhuk.Assistant.Core.UiAutomation;

/// <summary>
/// Runs the "ui" steps of an <see cref="ActionPlan"/> for <see cref="ActionPlanRunner"/> (Broker-UIA plan U1). Supported operations: click,
/// type_text (arg "text", or "secret_ref" resolved by the injected resolver) and read_text; anything else fails without a driver call. UI
/// steps have no snapshot, so they are never undoable and a failure is never rolled back. Outcomes carry fixed codes only.
/// </summary>
public sealed class UiStepExecutor : IStepExecutor
{
    public const string Ok = "ok";
    public const string ElementNotFound = "element_not_found";
    public const string SelectorEmpty = "selector_empty";
    public const string UnsupportedOperation = "unsupported_operation";
    public const string MissingValue = "missing_value";
    public const string SecretUnavailable = "secret_unavailable";

    private readonly UiAutomationService _service;
    private readonly Func<string, SecretOrText?>? _secrets;
    private readonly List<UiText> _readTexts = [];

    /// <summary><paramref name="secrets"/> maps a "secret_ref" to its value (plan U4); null: no secret can be typed.</summary>
    public UiStepExecutor(UiAutomationService service, Func<string, SecretOrText?>? secrets = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _secrets = secrets;
    }

    /// <summary>The texts read by read_text steps, in order; all untrusted. A plan built from them goes through <see cref="UiAutomationService.DerivePlan"/>.</summary>
    public IReadOnlyList<UiText> ReadTexts => _readTexts;

    public Task<StepSnapshot?> SnapshotAsync(ActionStep step, CancellationToken ct) => Task.FromResult<StepSnapshot?>(null);

    public async Task<StepOutcome> ExecuteAsync(ActionStep step, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Operation is not ("click" or "type_text" or "read_text"))
            return new StepOutcome(false, UnsupportedOperation);

        var selector = new UiSelector(Arg(step, "window_title"), Arg(step, "automation_id"), Arg(step, "name"), Arg(step, "control_type"));
        if (selector.IsEmpty)
            return new StepOutcome(false, SelectorEmpty);

        bool found;
        switch (step.Operation)
        {
            case "click":
                found = await _service.InvokeAsync(selector, ct).ConfigureAwait(false);
                break;
            case "type_text":
                var value = ValueOf(step, out var failure);
                if (value is null)
                    return new StepOutcome(false, failure);
                found = await _service.SetValueAsync(selector, value, ct).ConfigureAwait(false);
                break;
            default:
                var text = await _service.ReadTextAsync(selector, ct).ConfigureAwait(false);
                if (text is not null)
                    _readTexts.Add(text);
                found = text is not null;
                break;
        }

        return found ? new StepOutcome(true, Ok) : new StepOutcome(false, ElementNotFound);
    }

    public Task<bool> VerifyAsync(ActionStep step, StepOutcome outcome, CancellationToken ct) => Task.FromResult(outcome.Succeeded);

    // No snapshot is ever taken, so the runner never calls this; refuse loudly if it does.
    public Task RollbackAsync(ActionStep step, StepSnapshot snapshot, CancellationToken ct) =>
        throw new NotSupportedException("ui steps cannot be rolled back");

    private SecretOrText? ValueOf(ActionStep step, out string failure)
    {
        failure = MissingValue;
        if (step.Args.TryGetValue("secret_ref", out var reference) && !string.IsNullOrWhiteSpace(reference))
        {
            failure = SecretUnavailable;
            try
            {
                return _secrets?.Invoke(reference) is { IsSecret: true } secret ? secret : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        return step.Args.TryGetValue("text", out var text) ? SecretOrText.Text(text) : null;
    }

    private static string? Arg(ActionStep step, string name) => step.Args.TryGetValue(name, out var value) ? value : null;
}
