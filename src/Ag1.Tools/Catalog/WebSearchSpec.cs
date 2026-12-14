using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>web_search</c> tool (P7.4 contract 7, built in P6 by plan revision 76; design notes C21; providers
/// of 2026-12-03): the searches of <see cref="WebSearchProviders"/>, through the Host's egress in the network tier.
/// </summary>
internal sealed class WebSearchSpec : ToolSpec
{
    /// <summary>The origins a search may reach, whatever search the user chose. They are the approval's destinations.</summary>
    public static readonly IReadOnlyList<string> SearchOrigins = WebSearchProviders.Origins;

    /// <summary>The most characters of a snippet the model reads.</summary>
    public const int SnippetChars = 320;

    /// <summary>
    /// What a search that a service refused says (row D-P8-103): it is the service, not a rule of the chat; the refusing service is skipped
    /// for five minutes and the next search asks another, which is why a second search could work where the first did not.
    /// </summary>
    internal const string BlockedWords =
        "No results: a search service asked for a human check, which the harness cannot pass. This is the service, not a rule of this chat. "
        + "That service is skipped for 5 minutes and the next search asks another, so one more search can work; if it does not, use web_fetch for a URL you know.";

    /// <summary>What a search no service answered says: a fault of the services, which one more search may get past.</summary>
    internal const string UnavailableWords =
        "No results: no search service gave an answer that could be read. This is not a rule of this chat and not evidence that nothing exists; "
        + "search once more, or use web_fetch for a URL you know.";

    private const string Description =
        "Search the web for current facts, news, documentation or errors the workspace cannot answer: untrusted titles, URLs, "
        + "snippets and dates. Read the best results with web_fetch, several in one step.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["query"],
          "properties": {
            "query": { "type": "string", "minLength": 1, "maxLength": 500 },
            "maxResults": { "type": "integer", "minimum": 1, "maximum": 8, "description": "Default 5." },
            "recency": { "type": "string", "enum": ["day", "week", "month", "year"], "description": "Only pages this recent, for news." }
          }
        }
        """;

    public WebSearchSpec()
        : base(Network(ToolNames.WebSearch, Description, InputSchema, ["query"]))
    {
    }

    /// <inheritdoc />
    public override bool PlainFailures => true;

    /// <inheritdoc />
    public override string? Check(JsonElement arguments) =>
        Text(arguments, "query") is { } query && string.IsNullOrWhiteSpace(query) ? "$/query: give the words to search for" : null;

    /// <inheritdoc />
    public override IReadOnlyList<string>? Origins(JsonElement arguments) => SearchOrigins;

    /// <inheritdoc />
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
        [new ApprovalField("Search", Text(arguments, "query") ?? string.Empty)];

    /// <inheritdoc />
    public override ToolLevel? Level(ToolReceipt receipt) => ToolJson.ReadData<WebSearchData>(receipt.Data)?.Status switch
    {
        WebSearchStatus.Empty => new ToolLevel("notice", "No results."),
        WebSearchStatus.Blocked => new ToolLevel("unavailable", "Search unavailable: the search services refused automated searches for now."),
        WebSearchStatus.Unavailable => new ToolLevel("unavailable", "Search unavailable: no search service gave an answer that could be read."),
        _ => null,
    };

    /// <inheritdoc />
    public override IReadOnlyList<WebPageSource> WebSources(ToolReceipt receipt) =>
        ToolJson.ReadData<WebSearchData>(receipt.Data) is { } data ? [.. data.Sources.Select(static source => new WebPageSource(source.Address, source.Title, source.Host, source.Icon))] : [];

    /// <inheritdoc />
    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<WebSearchData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append("Web search: ").Append(OneLine(data.Query)).Append('\n');
        switch (data.Status)
        {
            case WebSearchStatus.Blocked:
                return text.Append(BlockedWords).Append('\n').ToString();
            case WebSearchStatus.Unavailable:
                return text.Append(UnavailableWords).Append('\n').ToString();
            case WebSearchStatus.Empty:
                return text.Append("No results. Try fewer or different words.\n").ToString();
        }

        for (int index = 0; index < data.Results.Count; index++)
        {
            WebResult result = data.Results[index];
            text.Append(CultureInfo.InvariantCulture, $"{index + 1}. {OneLine(result.Title)} — {result.Address}");
            string about = string.Join(", ", ((string?[])[result.Published, result.Publisher is { } publisher ? OneLine(publisher) : null]).Where(static part => !string.IsNullOrEmpty(part)));
            text.Append(about.Length > 0 ? " (" + about + ")\n" : "\n");
            string snippet = OneLine(result.Snippet);
            if (snippet.Length > 0)
            {
                text.Append("   ").Append(snippet.Length <= SnippetChars ? snippet : snippet[..SnippetChars].TrimEnd() + "…").Append('\n');
            }
        }

        if (data.Results.Count > 0)
        {
            text.Append("Next step: web_fetch ").Append(data.Results[0].Address).Append(" and other strong results, in one step, to read them. Cite the sources you use.\n");
        }

        return text.ToString();
    }

    /// <summary>A catalog entry of a tool in the network tier, with its egress path.</summary>
    internal static ToolCatalogEntry Network(string name, string description, string schema, IReadOnlyList<string> ruleArguments)
    {
        using JsonDocument document = JsonDocument.Parse(schema);
        return new ToolCatalogEntry(
            name,
            description,
            document.RootElement.Clone(),
            ToolEffect.Network,
            ContainmentTier.WriteNet,
            MutatesWorkspace: false,
            DurableState.None,
            Egress: true,
            ResultBudgetBytes: 24 * 1024,
            TimeoutMsDefault: 45_000,
            TimeoutMsMax: 60_000,
            EveryWorkingPhase,
            ruleArguments);
    }

    /// <summary>Text of the web on one line: its runs of white space, line breaks included, as one space.</summary>
    internal static string OneLine(string text) =>
        string.Join(' ', text.Split((char[])[' ', '\t', '\n', '\r', '\f', '\v', ' '], StringSplitOptions.RemoveEmptyEntries));
}
