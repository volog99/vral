namespace Ryzhuk.Assistant.Core.Research;

/// <param name="Title">Document title, or null when the page has none.</param>
/// <param name="Text">Plain text, at most the requested number of characters.</param>
/// <param name="Truncated">True when more text followed the cut.</param>
public sealed record ExtractedText(string? Title, string Text, bool Truncated);

/// <summary>Turns a quarantined body into plain text. The body is untrusted: an extractor never executes or follows anything in it.</summary>
public interface IContentExtractor
{
    /// <returns>The text, or null when <paramref name="contentType"/> is not supported.</returns>
    ExtractedText? Extract(Stream body, string contentType, int maxChars);
}
