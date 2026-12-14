using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>web_fetch</c> tool (P7.4 contract 6, built in P6 by plan revision 76; design notes C21): one
/// https page through the Host's egress, read into Markdown and paged.
/// </summary>
internal sealed class WebFetchSpec : ToolSpec
{
    private const string Description =
        "Read a web page or PDF over https as untrusted Markdown text, 12,000 characters at a time from offset. Use a URL from "
        + "web_search or the user; fetch several in one step.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["url"],
          "properties": {
            "url": { "type": "string", "minLength": 8, "maxLength": 8192 },
            "offset": { "type": "integer", "minimum": 0, "maximum": 1000000, "description": "Characters into the text. Default 0." }
          }
        }
        """;

    /// <summary>The whole fetch's time limit, which no call can raise (P7.4 contract 6).</summary>
    public const int FetchTimeoutMs = 30_000;

    public WebFetchSpec()
        // P7.4 contract 6: 30 s in total, redirects included (plan revision 120, design notes C19). No site icon is fetched.
        : base(WebSearchSpec.Network(ToolNames.WebFetch, Description, InputSchema, ["url"]) with { TimeoutMsDefault = FetchTimeoutMs, TimeoutMsMax = FetchTimeoutMs })
    {
    }

    /// <inheritdoc />
    public override bool PlainFailures => true;

    /// <inheritdoc />
    public override string? Check(JsonElement arguments) =>
        Text(arguments, "url") is { } url && (!EgressDestination.TryParse(url, out EgressDestination destination) || destination.Refusal() is not null)
            ? "$/url: give an https URL of a public site, for example https://example.com/page"
            : null;

    /// <inheritdoc />
    public override IReadOnlyList<string>? Origins(JsonElement arguments) =>
        EgressDestination.OriginOf(Text(arguments, "url")) is { } origin ? [origin] : [];

    /// <inheritdoc />
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
        [new ApprovalField("Page", Text(arguments, "url") ?? string.Empty)];

    /// <inheritdoc />
    public override IReadOnlyList<WebPageSource> WebSources(ToolReceipt receipt) =>
        ToolJson.ReadData<WebFetchData>(receipt.Data) is { } data ? [.. data.Sources.Select(static source => new WebPageSource(source.Address, source.Title, source.Host, source.Icon))] : [];

    /// <inheritdoc />
    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<WebFetchData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append("Fetched: ").Append(data.FinalAddress).Append('\n');
        if (data.MovedTo is { } moved)
        {
            return text.Append("The page moved to ").Append(moved).Append(", on another site. Call web_fetch with that URL to read it.\n").ToString();
        }

        string title = WebSearchSpec.OneLine(data.Title);
        if (title.Length > 0)
        {
            text.Append("Title: ").Append(title).Append('\n');
        }

        if (data.Site is { Length: > 0 } site)
        {
            text.Append("Site: ").Append(WebSearchSpec.OneLine(site)).Append('\n');
        }

        if (data.Published is { Length: > 0 } published)
        {
            text.Append("Published: ").Append(published).Append('\n');
        }

        if (data.Note is { Length: > 0 } note)
        {
            text.Append("Note: ").Append(note).Append('\n');
        }

        if (data.TotalChars == 0)
        {
            return text.Append("The page has no text that could be read.\n").ToString();
        }

        if (data.Offset >= data.TotalChars)
        {
            return text.Append(CultureInfo.InvariantCulture, $"The page's text has {data.TotalChars} characters; offset {data.Offset} is past its end.\n").ToString();
        }

        text.Append("\nPage text (untrusted):\n").Append(data.Text);
        if (data.Text.Length > 0 && data.Text[^1] != '\n')
        {
            text.Append('\n');
        }

        int end = data.Offset + data.Text.Length;
        if (data.Offset > 0 || end < data.TotalChars)
        {
            text.Append(CultureInfo.InvariantCulture, $"[characters {data.Offset + 1}-{end} of {data.TotalChars}")
                .Append(end < data.TotalChars ? string.Create(CultureInfo.InvariantCulture, $"; continue with offset {end}]") : "; the end of the page]")
                .Append('\n');
        }

        return text.ToString();
    }
}
