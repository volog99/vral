namespace Ryzhuk.Assistant.Core.UiAutomation;

/// <summary>
/// Finds one UI element of the owner's windows. At least one field must be set (<see cref="IsEmpty"/>): an empty selector would match
/// "any element", so <see cref="UiAutomationService"/> refuses it before the driver is called.
/// </summary>
public sealed record UiSelector(string? WindowTitle, string? AutomationId, string? Name, string? ControlType)
{
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(WindowTitle) && string.IsNullOrWhiteSpace(AutomationId)
        && string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(ControlType);
}

/// <summary>An element handle issued by the driver; opaque to the Core.</summary>
public sealed record UiElementRef(string Id);

/// <summary>
/// The UI Automation driver (Broker-UIA plan U1, level L1). The real one (FlaUI, user process) lives outside the Core; the Core only calls
/// it through <see cref="UiAutomationService"/>, which checks the selector and the emergency stop before every call.
/// </summary>
public interface IUiDriver
{
    /// <summary>Null when no element matches.</summary>
    Task<UiElementRef?> FindAsync(UiSelector selector, CancellationToken ct);

    Task InvokeAsync(UiElementRef element, CancellationToken ct);

    Task SetValueAsync(UiElementRef element, SecretOrText value, CancellationToken ct);

    /// <summary>Text shown on screen: untrusted, the service labels it before anyone else sees it.</summary>
    Task<string> ReadTextAsync(UiElementRef element, CancellationToken ct);
}

/// <summary>
/// A value typed into a field: plain text or a resolved secret (credentials arrive with plan U4). The value is reachable only through
/// <see cref="Reveal"/>, meant for the driver: <see cref="ToString"/> and serialization never show it, for text or secret alike.
/// </summary>
public sealed class SecretOrText
{
    private readonly string _value;

    private SecretOrText(string value, bool isSecret)
    {
        _value = value ?? throw new ArgumentNullException(nameof(value));
        IsSecret = isSecret;
    }

    public bool IsSecret { get; }

    public static SecretOrText Text(string value) => new(value, isSecret: false);

    public static SecretOrText Secret(string value) => new(value, isSecret: true);

    /// <summary>The value itself, for the driver only; never log, audit or return it.</summary>
    public string Reveal() => _value;

    public override string ToString() => IsSecret ? "SecretOrText(secret)" : "SecretOrText(text)";
}
