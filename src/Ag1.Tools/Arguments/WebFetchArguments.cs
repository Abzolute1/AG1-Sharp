using System.Text.Json.Serialization;

namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>web_fetch</c> (plan revision 76, C21).</summary>
/// <param name="Address">The https URL of the page.</param>
/// <param name="Offset">The character of the page's text to start at; 0 when absent.</param>
public sealed record WebFetchArguments([property: JsonPropertyName("url")] string Address, int? Offset = null);
