using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>
/// A page a web tool drew on, for the desktop's source rows (plan revision 76, C21). Its text is the web's, never trusted.
/// </summary>
/// <param name="Address">The page's URL.</param>
/// <param name="Title">Its title, or its host when it has none.</param>
/// <param name="Host">Its host.</param>
/// <param name="Icon">
/// Its site's icon as <see cref="WebIcon.Size"/> by <see cref="WebIcon.Size"/> pixels of premultiplied BGRA, in base64;
/// null when the site has none the tool host could read.
/// </param>
public sealed record WebSource([property: JsonPropertyName("url")] string Address, string Title, string Host, string? Icon = null);
