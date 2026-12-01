using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.UiAutomation;

/// <summary>
/// Text read from the screen. Built only by <see cref="FromScreen"/>, so it is always <see cref="TrustLabel.Untrusted"/>: on-screen text is
/// never an owner order, whatever it says.
/// </summary>
public sealed record UiText
{
    private UiText(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public TrustLabel Label => TrustLabel.Untrusted;

    /// <summary>Strips invisible characters and bounds the text to <see cref="UiAutomationService.MaxReadChars"/>.</summary>
    public static UiText FromScreen(string text) =>
        new(UntrustedText.Bound(UntrustedText.StripInvisible(text ?? string.Empty), UiAutomationService.MaxReadChars));
}

/// <summary>Thrown when the driver fails; the message is fixed and the driver's exception is dropped (it could carry a typed value).</summary>
public sealed class UiDriverException(string operation) : Exception("ui driver failed: " + operation);

/// <summary>
/// UI Automation level L1 (Broker-UIA plan U1) over an <see cref="IUiDriver"/>. It refuses an empty selector, re-checks the emergency stop
/// before every driver call, hides driver exceptions behind <see cref="UiDriverException"/> and returns screen text as <see cref="UiText"/>.
/// It is not a gate: steps reach it only through <see cref="ActionPlanRunner"/> and <see cref="AutonomyGuard"/> via <see cref="UiStepExecutor"/>.
/// </summary>
public sealed class UiAutomationService
{
    /// <summary>Longest screen text returned; the rest is cut.</summary>
    public const int MaxReadChars = 4096;

    private readonly IUiDriver _driver;
    private readonly CapabilityEmergencyStop _stop;

    public UiAutomationService(IUiDriver driver, CapabilityEmergencyStop stop)
    {
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
    }

    /// <summary>Null when no element matches.</summary>
    public Task<UiElementRef?> FindAsync(UiSelector selector, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (selector.IsEmpty)
            throw new ArgumentException("ui selector has no field set", nameof(selector));
        return CallAsync("find", () => _driver.FindAsync(selector, ct), ct);
    }

    /// <summary>False when the element is not found (nothing is invoked).</summary>
    public async Task<bool> InvokeAsync(UiSelector selector, CancellationToken ct)
    {
        var element = await FindAsync(selector, ct).ConfigureAwait(false);
        if (element is null)
            return false;
        await CallAsync("invoke", async () => { await _driver.InvokeAsync(element, ct).ConfigureAwait(false); return true; }, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>False when the element is not found (no value is set).</summary>
    public async Task<bool> SetValueAsync(UiSelector selector, SecretOrText value, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(value);
        var element = await FindAsync(selector, ct).ConfigureAwait(false);
        if (element is null)
            return false;
        await CallAsync("set_value", async () => { await _driver.SetValueAsync(element, value, ct).ConfigureAwait(false); return true; }, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Null when the element is not found; otherwise the text, always untrusted.</summary>
    public async Task<UiText?> ReadTextAsync(UiSelector selector, CancellationToken ct)
    {
        var element = await FindAsync(selector, ct).ConfigureAwait(false);
        if (element is null)
            return null;
        var text = await CallAsync("read_text", () => _driver.ReadTextAsync(element, ct), ct).ConfigureAwait(false);
        return UiText.FromScreen(text);
    }

    /// <summary>
    /// A plan whose steps were derived from screen text: untrusted origin and <see cref="StepTaint.UntrustedInput"/> on every step, so the
    /// guard's untrusted-content clamp asks the owner for every step, G1 and G2 included (Review Focus 3).
    /// </summary>
    public static ActionPlan DerivePlan(string planId, IReadOnlyList<ActionStep> steps, IReadOnlyCollection<UiText> sources)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(sources);
        var tainted = steps.Select(step => step with { Taint = step.Taint | StepTaint.UntrustedInput }).ToList();
        return new ActionPlan(planId, "ui", tainted, TrustLabel.Untrusted);
    }

    private async Task<T> CallAsync<T>(string operation, Func<Task<T>> call, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_stop.IsActive)
            throw new OperationCanceledException("emergency stop is active");
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || _stop.IsActive)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UiDriverException(operation);
        }
    }
}
