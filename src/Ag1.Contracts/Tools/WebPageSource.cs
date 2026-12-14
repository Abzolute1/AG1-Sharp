using System.Text.Json.Serialization;

namespace Ag1.Contracts.Tools;

/// <summary>
/// A web page a call drew on, for display (plan revision 76, design notes C21). Its text is the web's
/// and never trusted.
/// </summary>
/// <param name="Address">The page's URL.</param>
/// <param name="Title">Its title, or its host.</param>
/// <param name="Host">Its host.</param>
/// <param name="Icon">Its site's icon as 32 by 32 premultiplied BGRA in base64; null when there is none.</param>
public sealed record WebPageSource([property: JsonPropertyName("url")] string Address, string Title, string Host, string? Icon = null);
