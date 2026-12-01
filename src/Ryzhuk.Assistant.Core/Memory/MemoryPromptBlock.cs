namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>FEATS4a: a prompt memory block and the ids of the items whose content is in its text (never the text of an item).</summary>
public sealed record MemoryPromptBlock(string Text, IReadOnlyList<string> ItemIds);
