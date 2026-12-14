using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>A bounded network-to-workspace bridge for a discovered editorial image.</summary>
internal sealed class WebDownloadSpec : ToolSpec
{
    private const string Description =
        "Download one public HTTPS raster image into the workspace after finding its URL with web_search or web_fetch. "
        + "The Host, not the shell, reaches the site; only JPEG, PNG or WebP up to 8 MiB are accepted. Give a workspace path and "
        + "expectedSha256 (the word \"absent\" for a new file). The result records the final URL, media type and bytes; then record "
        + "the source and credit in the project's asset notes.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["url", "path", "expectedSha256"],
          "properties": {
            "url": { "type": "string", "minLength": 8, "maxLength": 8192 },
            "path": { "type": "string", "minLength": 1 },
            "expectedSha256": { "type": "string", "minLength": 6, "maxLength": 64, "description": "64 lowercase hex digits, or the literal word absent for a new file." }
          }
        }
        """;

    public WebDownloadSpec()
        : base(new ToolCatalogEntry(
            ToolNames.WebDownload,
            Description,
            JsonDocument.Parse(InputSchema).RootElement.Clone(),
            ToolEffect.Network,
            ContainmentTier.WriteNet,
            MutatesWorkspace: true,
            DurableState.None,
            Egress: true,
            ToolLimits.SmallResultBytes,
            TimeoutMsDefault: 60_000,
            TimeoutMsMax: 60_000,
            ChangingPhases,
            ["url", "path"]))
    {
    }

    public override bool PlainFailures => true;

    public override (string Name, bool Optional)? ForgivenPath => ("path", false);

    public override string? Check(JsonElement arguments) =>
        Text(arguments, "url") is { } url && (!EgressDestination.TryParse(url, out EgressDestination destination) || destination.Refusal() is not null)
            ? "$/url: give an https URL of a public site, for example https://images.example.com/photo.jpg"
            : CheckPath(arguments, "path")
            ?? (ExpectedDigest.TryParse(Text(arguments, "expectedSha256"), out _) ? null : "$/expectedSha256: expected 64 lowercase hex digits, or the word absent for a new file");

    public override IReadOnlyList<string>? Origins(JsonElement arguments) =>
        EgressDestination.OriginOf(Text(arguments, "url")) is { } origin ? [origin] : [];

    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
    [
        new ApprovalField("Image URL", Text(arguments, "url") ?? string.Empty),
        new ApprovalField("Workspace path", Text(arguments, "path") ?? string.Empty),
        new ApprovalField("Expected state", Text(arguments, "expectedSha256") ?? string.Empty),
    ];

    public override IReadOnlyList<WebPageSource> WebSources(ToolReceipt receipt) =>
        ToolJson.ReadData<WebDownloadData>(receipt.Data) is { } data
            ? [.. data.Sources.Select(static source => new WebPageSource(source.Address, source.Title, source.Host, source.Icon))]
            : [];

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<WebDownloadData>(receipt.Data) is not { } data || receipt.Target is not { } target)
        {
            return receipt.Data.GetRawText();
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"Downloaded {data.MediaType} to {target.Path}: {data.Bytes} bytes\nsource: {data.FinalAddress}\nafter: {ExpectedDigest.Format(target.After)}\n");
    }
}
