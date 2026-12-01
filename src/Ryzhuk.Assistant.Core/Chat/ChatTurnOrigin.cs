using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// TASK-043b: the origin stored with every chat turn (<c>chat_turns.origin_type</c> and <c>origin_channel</c>). The type is the wire
/// name of <see cref="ActionOriginType"/> ("owner_command", "self_initiative", "untrusted_content"), with two additions:
/// "owner_command_low_confidence" for an owner command whose ASR confidence was below the configured threshold (voice), and
/// "assistant" for the assistant's own replies. Only a stored "owner_command" is the owner's word: everything else, including a
/// turn with no stored origin (written before this existed), is not, and must never be summarized or learned as the owner's.
/// </summary>
public static class ChatTurnOrigin
{
    public const string OwnerCommand = "owner_command";
    public const string OwnerCommandLowConfidence = "owner_command_low_confidence";
    public const string Assistant = "assistant";
    public const string UntrustedContent = "untrusted_content";

    /// <summary>True when <paramref name="origin"/> is an owner command that passed the ASR confidence threshold.</summary>
    public static bool IsOwner(ActionOrigin origin) =>
        origin.Type == ActionOriginType.OwnerCommand && origin.BelowConfidenceThreshold != true;

    /// <summary>True only for a user turn stored as an owner command (a NULL origin is NOT the owner).</summary>
    public static bool IsOwnerTurn(ChatTurn turn) => turn.Role == "user" && turn.Origin == OwnerCommand;

    /// <summary>The origin type stored with a user turn.</summary>
    public static string TypeOf(ActionOrigin origin) =>
        origin.Type == ActionOriginType.OwnerCommand && !IsOwner(origin) ? OwnerCommandLowConfidence : WireName(origin.Type);

    /// <summary>The wire name of the origin channel (e.g. "telegram"), or null when the origin carries none.</summary>
    public static string? ChannelOf(ActionOrigin origin) => origin.Channel is { } channel ? WireName(channel) : null;

    private static string WireName<T>(T value) where T : struct, Enum => JsonSerializer.Serialize(value, RyzhukJson.Options).Trim('"');
}
