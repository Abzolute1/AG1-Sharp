using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Each way to connect to an entry, as the review pane shows it and <c>mcp.catalog.add</c> takes it (the owner's request of 2026-12-03).
/// An address is reached through the Host's egress and installs nothing. A package is installed once, at its exact version, into
/// AG1 Sharp's own folder, and run in one of the access levels the product has: in a sandbox with no internet, which works for servers
/// that need only local files; or with the user's full rights, where a server cannot run otherwise. A sandbox with internet to the
/// hosts an entry declares is shown and not offered: a sandboxed program cannot reach the network in this version, only the Host can.
/// </summary>
internal static class CatalogOptions
{
    /// <summary>What a sandbox with no internet may do, in one line.</summary>
    public const string ContainedRisk = "Runs in a sandbox: it can read and change files in the session's folder and nothing else, and it has no internet.";

    /// <summary>What a sandbox with internet would do, in one line.</summary>
    public const string InternetRisk = "Runs in a sandbox that can reach only the internet hosts it declares, through AG1 Sharp.";

    /// <summary>What the user's full rights let a server do, in one line.</summary>
    public const string FullRisk = "Runs as you: it can read and change all your files, use the internet and act with your accounts on this PC. Choose it only for a publisher you trust.";

    /// <summary>Why a sandbox with internet is not offered.</summary>
    public const string NoInternetYet =
        "Not available yet: a program in AG1 Sharp's sandbox cannot reach the internet in this version; only the Host makes web requests, for itself. A server that needs the internet runs with full rights.";

    /// <summary>The pane's lead.</summary>
    public const string Review =
        "Review its description, publisher and ways to connect here. Nothing is installed or connected until you choose a way and add it; it is tested at once, and each of its tools waits for your approval before the agent may use it.";

    /// <summary>What is said of the tools before a test.</summary>
    public const string ToolsNote = "The registry does not list a server's tools. They are listed when it is added and tested.";

    /// <summary>Every way to connect to <paramref name="entry"/> on this PC, addresses first.</summary>
    public static IReadOnlyList<CatalogOption> Of(CatalogEntry entry, PackageFacts facts)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(facts);
        var options = new List<CatalogOption>();
        for (int at = 0; at < entry.Remotes.Count; at++)
        {
            options.Add(Remote("remote-" + (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), entry.Remotes[at]));
        }

        for (int at = 0; at < entry.Packages.Count; at++)
        {
            options.Add(Package("local-" + (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), entry.Packages[at], facts));
        }

        return options;
    }

    private static CatalogOption Remote(string id, CatalogRemote remote)
    {
        bool streamable = string.Equals(remote.Type, "streamable-http", StringComparison.OrdinalIgnoreCase);
        string label = streamable ? "Remote server" : "Remote server (older SSE connection)";
        string? unsupported = streamable ? null : "This address uses the older SSE connection, which AG1 Sharp does not speak. Choose another way if it has one.";
        var body = new McpCatalogOptionBody(
            id,
            "remote",
            label,
            "Connects to " + remote.Url + " through AG1 Sharp's own connection to the internet. Nothing is installed on this PC.",
            unsupported is null,
            [],
            [.. remote.Inputs.Select(static input => input.Body())],
            unsupported,
            remote.Url);
        return new CatalogOption(id, remote, null, body);
    }

    private static CatalogOption Package(string id, CatalogPackage package, PackageFacts facts)
    {
        PackagePlan plan = PackagePlan.Of(package);
        string label = plan.Kind switch
        {
            PackageKind.Npm => $"npm package {package.Identifier} {plan.Version}",
            PackageKind.Python => $"Python package {package.Identifier} {plan.Version}",
            PackageKind.Docker => $"Docker image {plan.Image}",
            _ => $"{package.RegistryType} package {package.Identifier}",
        };
        string? unsupported = plan.Refusal;
        IReadOnlyList<McpCatalogAccessBody> access = unsupported is null ? Access(plan, facts) : [];
        string summary = plan.Kind == PackageKind.Docker
            ? $"Fetches the image {plan.Image} once with Docker and runs it with Docker when a session uses it."
            : $"Installs {package.Identifier} {plan.Version} once, at that exact version, into AG1 Sharp's own folder without running its install scripts, and starts it when a session uses it.";
        var body = new McpCatalogOptionBody(
            id,
            "local",
            label,
            summary,
            unsupported is null,
            access,
            [.. package.Inputs.Select(static input => input.Body())],
            unsupported,
            null,
            plan.Kind == PackageKind.Docker ? plan.Image : package.Identifier + " " + plan.Version,
            Runtime(plan.Kind),
            unsupported is null ? Needs(plan.Kind, facts) : null);
        return new CatalogOption(id, null, package, body);
    }

    /// <summary>The access levels a package may run in on this PC, the first that can be chosen recommended.</summary>
    private static IReadOnlyList<McpCatalogAccessBody> Access(PackagePlan plan, PackageFacts facts)
    {
        string? containedWhy = plan.Kind switch
        {
            PackageKind.Npm when facts.Node is null => "Node.js was not found on this PC. Install it from nodejs.org, then look again.",
            PackageKind.Npm when !facts.NodeContained => "Node.js is not open to sandboxes yet. Grant its folder once on the Toolchains page, or with: ag1s toolchain grant \"" + Path.GetDirectoryName(facts.Node) + "\"",
            PackageKind.Npm => null,
            PackageKind.Python => "A Python server runs on a Python that AG1 Sharp's sandbox cannot reach yet. Choose full rights to use it.",
            _ => "Docker runs as you and cannot run inside AG1 Sharp's sandbox. Choose full rights to use it.",
        };
        string? runtime = plan.Kind switch
        {
            PackageKind.Npm => facts.Node,
            PackageKind.Python => facts.Uv,
            _ => facts.Docker,
        };
        string? fullWhy = runtime is not null ? null : plan.Kind switch
        {
            PackageKind.Npm => "Node.js was not found on this PC. Install it from nodejs.org, then look again.",
            PackageKind.Python => "uv was not found on this PC. Install it from docs.astral.sh/uv, then look again.",
            _ => "Docker was not found on this PC. Install Docker Desktop, then look again.",
        };
        return
        [
            new(McpCatalogAccess.Contained, "In a sandbox, no internet", ContainedRisk, containedWhy is null, containedWhy, Recommended: containedWhy is null),
            new(McpCatalogAccess.Internet, "In a sandbox, with internet", InternetRisk, false, NoInternetYet),
            new(McpCatalogAccess.Full, "With your full rights", FullRisk, fullWhy is null, fullWhy, Recommended: containedWhy is not null && fullWhy is null),
        ];
    }

    private static string? Runtime(PackageKind kind) => kind switch
    {
        PackageKind.Npm => "node",
        PackageKind.Python => "python (uv)",
        PackageKind.Docker => "docker",
        _ => null,
    };

    private static string Needs(PackageKind kind, PackageFacts facts) => kind switch
    {
        PackageKind.Npm => facts.Node is null ? "Node.js: not found on this PC." : $"Node.js: found at {facts.Node}; {(facts.NodeContained ? "open to sandboxes" : "not open to sandboxes")}.",
        PackageKind.Python => facts.Uv is null ? "uv: not found on this PC." : $"uv: found at {facts.Uv}.",
        _ => facts.Docker is null ? "Docker: not found on this PC." : $"Docker: found at {facts.Docker}.",
    };
}
