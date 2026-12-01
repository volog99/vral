using System.Globalization;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// Intestazioni comuni con il proxy di Ryzhuk OS (T-014, interfaccia da non cambiare):
/// X-Ryzhuk-Origin-Type, X-Ryzhuk-Origin-Channel, X-Ryzhuk-Command-Id (opzionale),
/// X-Ryzhuk-Asr-Confidence (opzionale). Un endpoint che modifica stato senza
/// X-Ryzhuk-Origin-Type risponde 400 con errore esplicito (contratto T-013).
/// </summary>
public static class ActionOriginHeaderParser
{
    public const string OriginTypeHeader = "X-Ryzhuk-Origin-Type";
    public const string OriginChannelHeader = "X-Ryzhuk-Origin-Channel";
    public const string CommandIdHeader = "X-Ryzhuk-Command-Id";
    public const string AsrConfidenceHeader = "X-Ryzhuk-Asr-Confidence";

    public static bool TryParse(IHeaderDictionary headers, double asrMinConfidence, out ActionOrigin origin, out string error)
    {
        origin = null!;
        error = "";

        if (!headers.TryGetValue(OriginTypeHeader, out var typeValues) || string.IsNullOrWhiteSpace(typeValues.ToString()))
        {
            error = $"intestazione mancante: {OriginTypeHeader} (rz.data.action_origin, RFC-008 §4)";
            return false;
        }

        if (!TryParseOriginType(typeValues.ToString(), out var type))
        {
            error = $"{OriginTypeHeader} non valido: atteso owner_command|self_initiative|untrusted_content";
            return false;
        }

        OriginChannel? channel = null;
        if (headers.TryGetValue(OriginChannelHeader, out var channelValues) && !string.IsNullOrWhiteSpace(channelValues.ToString()))
        {
            if (!TryParseChannel(channelValues.ToString(), out var parsedChannel))
            {
                error = $"{OriginChannelHeader} non valido";
                return false;
            }

            channel = parsedChannel;
        }

        if (type == ActionOriginType.OwnerCommand && channel is null)
        {
            error = $"{OriginChannelHeader} obbligatorio quando {OriginTypeHeader}=owner_command";
            return false;
        }

        double? asrConfidence = null;
        if (headers.TryGetValue(AsrConfidenceHeader, out var asrValues) && !string.IsNullOrWhiteSpace(asrValues.ToString()))
        {
            if (!double.TryParse(asrValues.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedConfidence) || parsedConfidence is < 0 or > 1)
            {
                error = $"{AsrConfidenceHeader} non valido: atteso un numero in [0,1]";
                return false;
            }

            asrConfidence = parsedConfidence;
        }

        if (channel == OriginChannel.Voice && asrConfidence is null)
        {
            error = $"{AsrConfidenceHeader} obbligatorio quando {OriginChannelHeader}=voice";
            return false;
        }

        var commandId = headers.TryGetValue(CommandIdHeader, out var commandIdValues) ? commandIdValues.ToString() : null;

        origin = new ActionOrigin
        {
            Type = type,
            Channel = channel,
            InheritedFrom = string.IsNullOrWhiteSpace(commandId) ? null : commandId,
            AsrConfidence = asrConfidence,
            BelowConfidenceThreshold = asrConfidence.HasValue ? asrConfidence.Value < asrMinConfidence : null,
        };
        return true;
    }

    private static bool TryParseOriginType(string value, out ActionOriginType type)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "owner_command": type = ActionOriginType.OwnerCommand; return true;
            case "self_initiative": type = ActionOriginType.SelfInitiative; return true;
            case "untrusted_content": type = ActionOriginType.UntrustedContent; return true;
            default: type = default; return false;
        }
    }

    private static bool TryParseChannel(string value, out OriginChannel channel)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "ryzhuk_os_panel_token": channel = OriginChannel.RyzhukOsPanelToken; return true;
            case "assistant_owner_session": channel = OriginChannel.AssistantOwnerSession; return true;
            case "local_cli": channel = OriginChannel.LocalCli; return true;
            case "voice": channel = OriginChannel.Voice; return true;
            case "telegram": channel = OriginChannel.Telegram; return true;
            default: channel = default; return false;
        }
    }
}
