namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>The mission no longer has the content the owner authorized (TRUST10B2); the approve did nothing and the mission is unchanged. The message names no content.</summary>
public sealed class MissionContentChangedException() : InvalidOperationException("mission content changed after the authorization");
