using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>What <c>web_fetch</c> read (plan revision 76, C21).</summary>
/// <param name="Address">The URL asked for.</param>
/// <param name="FinalAddress">The URL that answered, after redirects within its origin.</param>
/// <param name="Title">The page's title, possibly empty.</param>
/// <param name="Text">The page's text from <paramref name="Offset"/>, at most one page of it.</param>
/// <param name="Offset">The character of the whole text this part starts at.</param>
/// <param name="TotalChars">The length of the whole text.</param>
/// <param name="Sources">The page with its site's icon, for the desktop.</param>
/// <param name="MovedTo">Where a redirect to another origin pointed, when one was not followed; null otherwise.</param>
/// <param name="Site">The site's own name for itself (such as <c>Wikipedia</c>), when the page says; null otherwise.</param>
/// <param name="Published">When the page says it was published or last changed, as <c>yyyy-MM-dd</c>; null when it does not.</param>
/// <param name="Note">A plain line about how the page was read (cut at the size limit, the text of a PDF); null when there is none.</param>
public sealed record WebFetchData([property: JsonPropertyName("url")] string Address, [property: JsonPropertyName("finalUrl")] string FinalAddress, string Title, string Text, int Offset, int TotalChars, IReadOnlyList<WebSource> Sources, string? MovedTo = null, string? Site = null, string? Published = null, string? Note = null);
