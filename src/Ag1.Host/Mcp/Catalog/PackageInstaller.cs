using System.Security.Cryptography;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Mcp;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Installs a catalog package once, at its exact version, into AG1 Sharp's own folder (the owner's request of 2026-12-03), with the
/// owner's own installer run with the owner's rights, so that no code of the package runs while it is installed: npm with
/// <c>--ignore-scripts</c>, checking every file against the registry's integrity hashes and recording them in its lock file; uv with
/// <c>--no-build</c> (built wheels only) into a tool folder of its own; Docker fetching the image by its tag or digest. A package is installed into a folder of its own name and version,
/// first under <c>.partial</c>, renamed only when whole; one installed already is used as it is.
/// </summary>
internal sealed class PackageInstaller(IUserPrograms programs)
{
    /// <summary>The most an install may take.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    private const string Manifest = "ag1s-package.json";

    /// <summary>Installs <paramref name="package"/> of <paramref name="entry"/> and answers how to start it.</summary>
    /// <exception cref="McpException">The installer is missing, failed, or the package holds no program to start.</exception>
    public async Task<InstalledProgram> InstallAsync(CatalogEntry entry, CatalogPackage package, PackagePlan plan, PackageFacts facts, WorkspaceId workspace, bool requiresContainedNode, IReadOnlyDictionary<string, string> values, IReadOnlyList<string> environment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(facts);
        string[] arguments = [.. package.PackageArguments.SelectMany(argument => argument.Render(values))];
        switch (plan.Kind)
        {
            case PackageKind.Npm:
                string node = facts.Node ?? throw Failed("Node.js was not found on this PC. Install it from nodejs.org, then add the server again.");
                string cli = facts.NpmCli ?? throw Failed("npm was not found beside Node.js. Repair the Node.js install, then add the server again.");
                string folder = await EnsureAsync(facts.Root, entry, plan.Version!, inPlace: false, async (partial, token) =>
                {
                    await RunAsync(workspace, node, [cli, "install", "--prefix", partial, "--no-audit", "--no-fund", "--ignore-scripts", "--save-exact", "--loglevel=error", package.Identifier + "@" + plan.Version], null, "npm", token).ConfigureAwait(false);
                    _ = NpmProgramOf(partial, package.Identifier, facts, requiresContainedNode);
                }, cancellationToken).ConfigureAwait(false);
                NpmProgram admitted = NpmProgramOf(folder, package.Identifier, facts, requiresContainedNode);
                return new InstalledProgram(admitted.Runtime.Path, [admitted.Entry, .. arguments], folder);
            case PackageKind.Python:
                string uv = facts.Uv ?? throw Failed("uv was not found on this PC. Install it from docs.astral.sh/uv, then add the server again.");
                string tools = await EnsureAsync(facts.Root, entry, plan.Version!, inPlace: true, (partial, token) => RunAsync(workspace, uv, ["tool", "install", "--force", "--no-build", package.Identifier + "==" + plan.Version], UvFolders(partial), "uv", token), cancellationToken).ConfigureAwait(false);
                return new InstalledProgram(PythonEntry(tools, package.Identifier), arguments, tools);
            case PackageKind.Docker:
                string docker = facts.Docker ?? throw Failed("Docker was not found on this PC. Install Docker Desktop, then add the server again.");
                await RunAsync(workspace, docker, ["pull", plan.Image!], null, "docker pull", cancellationToken).ConfigureAwait(false);
                string[] runtime = [.. package.RuntimeArguments.SelectMany(argument => argument.Render(values))];
                string[] flags = [.. environment.Where(variable => !runtime.Contains(variable, StringComparer.Ordinal)).SelectMany(static variable => new[] { "-e", variable })];
                return new InstalledProgram(docker, ["run", "-i", "--rm", .. runtime, .. flags, plan.Image!, .. arguments], null);
            default:
                throw Failed(plan.Refusal ?? "This package cannot be installed.");
        }
    }

    /// <summary>
    /// A folder for the package of its own name and version, installed by <paramref name="install"/> unless it is already: under
    /// <c>.partial</c> and renamed when whole, or, <paramref name="inPlace"/>, where it stays (uv writes its own path into what it installs).
    /// </summary>
    private static async Task<string> EnsureAsync(string root, CatalogEntry entry, string version, bool inPlace, Func<string, CancellationToken, Task> install, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(root, Safe(entry.Id), Safe(version));
        if (File.Exists(Path.Combine(folder, Manifest)))
        {
            return folder;
        }

        string partial = inPlace ? folder : folder + ".partial";
        if (Directory.Exists(partial))
        {
            Directory.Delete(partial, recursive: true);
        }

        Directory.CreateDirectory(partial);
        try
        {
            await install(partial, cancellationToken).ConfigureAwait(false);
            await WriteManifestAsync(partial, entry, version, cancellationToken).ConfigureAwait(false);
            if (!inPlace)
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }

                Directory.Move(partial, folder);
            }

            return folder;
        }
        catch
        {
            // What a failed install left is AG1 Sharp's own and incomplete: it is not kept.
            if (Directory.Exists(partial))
            {
                Directory.Delete(partial, recursive: true);
            }

            throw;
        }
    }

    private async Task RunAsync(WorkspaceId workspace, string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? variables, string what, CancellationToken cancellationToken)
    {
        (int exit, _, string errors) = await UserPrograms.RunAsync(programs, workspace, executable, arguments, variables, Limit, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            string said = CatalogText.Clean(string.Join(' ', errors.Split('\n').Reverse().Take(6).Reverse()), 600) ?? "it said nothing";
            throw Failed(exit < 0 ? $"{what} took longer than {Limit.TotalMinutes} minutes and was stopped." : $"{what} failed (exit code {exit}): {said}");
        }
    }

    /// <summary>The script an npm package names as its program, inside its own folder.</summary>
    private static NpmProgram NpmProgramOf(string folder, string identifier, PackageFacts facts, bool requiresContainedNode)
    {
        string package = Path.Combine(folder, "node_modules", Path.Combine(identifier.Split('/')));
        string described = Path.Combine(package, "package.json");
        if (!File.Exists(described))
        {
            throw Failed($"npm did not install {identifier}.");
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(described));
        string? relative = null;
        string? engine = null;
        if (document.RootElement.TryGetProperty("engines", out JsonElement engines) && engines.ValueKind == JsonValueKind.Object
            && engines.TryGetProperty("node", out JsonElement node) && node.ValueKind == JsonValueKind.String)
        {
            engine = node.GetString();
        }
        if (document.RootElement.TryGetProperty("bin", out JsonElement bin))
        {
            string own = identifier[(identifier.LastIndexOf('/') + 1)..];
            relative = bin.ValueKind == JsonValueKind.String ? bin.GetString()
                : bin.ValueKind == JsonValueKind.Object ? (bin.EnumerateObject().FirstOrDefault(entry => string.Equals(entry.Name, own, StringComparison.Ordinal)).Value is { ValueKind: JsonValueKind.String } named ? named.GetString() : bin.EnumerateObject().Select(static entry => entry.Value.GetString()).FirstOrDefault())
                : null;
        }

        string script = relative is null ? string.Empty : Path.GetFullPath(Path.Combine(package, relative));
        if (relative is null || !script.StartsWith(Path.GetFullPath(package) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(script))
        {
            throw Failed($"{identifier} names no program to start inside its own folder.");
        }

        NodeRuntime runtime = NodeFor(identifier, engine, facts, requiresContainedNode);
        return new NpmProgram(script, runtime);
    }

    private static NodeRuntime NodeFor(string identifier, string? engine, PackageFacts facts, bool requiresContainedNode)
    {
        IReadOnlyList<NodeRuntime> candidates = facts.Runtimes;
        if (candidates.Count == 0)
        {
            throw Failed("Node.js was not found on this PC. Install it from nodejs.org, then add the server again.");
        }

        if (engine is not null && !NodeEngines.IsValid(engine, out string? rangeRefusal))
        {
            throw Failed($"{identifier} has {rangeRefusal}; AG1 did not register it.");
        }

        IEnumerable<NodeRuntime> available = requiresContainedNode ? candidates.Where(static candidate => candidate.Contained) : candidates;
        NodeRuntime? selected = available.FirstOrDefault(candidate => engine is null || candidate.Version is { } version && NodeEngines.Satisfies(engine, version, out _));
        if (selected is not null)
        {
            return selected;
        }

        string seen = string.Join(", ", candidates.Select(static candidate => candidate.Version is { } version ? version + " at " + candidate.Path : "an unversioned Node at " + candidate.Path));
        string scope = requiresContainedNode ? " open to sandboxes" : string.Empty;
        throw Failed(engine is null
            ? $"No Node.js runtime{scope} is available to run {identifier}."
            : $"{identifier} requires Node.js {engine}, but AG1 found {seen}. Install a compatible Node.js release{scope}, then add the server again.");
    }

    private sealed record NpmProgram(string Entry, NodeRuntime Runtime);

    /// <summary>The program uv put in the tool folder's <c>bin</c>: the one there, or the one named as the package is.</summary>
    private static string PythonEntry(string folder, string identifier)
    {
        string bin = Path.Combine(folder, "bin");
        string[] found = Directory.Exists(bin) ? Directory.GetFiles(bin, "*.exe") : [];
        string wanted = identifier.Replace('_', '-').ToUpperInvariant();
        return found.Length == 1 ? found[0]
            : found.FirstOrDefault(file => string.Equals(Path.GetFileNameWithoutExtension(file).Replace('_', '-').ToUpperInvariant(), wanted, StringComparison.Ordinal))
            ?? throw Failed($"uv installed {identifier}, but it holds {found.Length} programs and none is named as the package is.");
    }

    private static Dictionary<string, string> UvFolders(string folder) => new(StringComparer.Ordinal)
    {
        ["UV_TOOL_DIR"] = Path.Combine(folder, "tools"),
        ["UV_TOOL_BIN_DIR"] = Path.Combine(folder, "bin"),
    };

    private static async Task WriteManifestAsync(string folder, CatalogEntry entry, string version, CancellationToken cancellationToken)
    {
        string lockFile = Path.Combine(folder, "package-lock.json");
        string? locked = File.Exists(lockFile) ? Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(lockFile, cancellationToken).ConfigureAwait(false))) : null;
        await using FileStream stream = File.Create(Path.Combine(folder, Manifest));
        await using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("id", entry.Id);
        writer.WriteString("version", version);
        writer.WriteString("lockSha256", locked);
        writer.WriteEndObject();
    }

    /// <summary>A name as a folder's: lower-case letters, digits, <c>.</c>, <c>_</c> and <c>-</c>.</summary>
    public static string Safe(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new string([.. name.ToLowerInvariant().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-')]).Trim('.');
    }

    private static McpException Failed(string why) => new(ErrorCodes.McpPackageFailed, why);
}
