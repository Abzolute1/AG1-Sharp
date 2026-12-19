using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Mcp;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// A reviewed entry turned into what <c>mcp.add</c> registers (2026-12-03): an address with its keys kept in the vault by reference; a
/// package installed once at its exact version without running its scripts, and run in a sandbox or with the owner's full rights as
/// chosen; ways that cannot work refused with their reason, before anything is stored or installed.
/// </summary>
public sealed class CatalogAddTests : IDisposable
{
    private static readonly WorkspaceId Home = WorkspaceId.Parse("wsp_01934d2e000070008000000000000001");

    private readonly TestFolder _folder = new();
    private readonly MemorySecrets _secrets = new();
    private readonly FakePrograms _programs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Each_way_to_connect_says_whether_it_can_be_added_and_how_a_package_may_run_with_its_risk()
    {
        IReadOnlyList<CatalogOption> context7 = CatalogOptions.Of(await EntryAsync("io.github.upstash/context7"), Facts(nodeContained: true));
        IReadOnlyList<CatalogOption> playwright = CatalogOptions.Of(await EntryAsync("microsoft/playwright-mcp"), Facts(nodeContained: true));
        IReadOnlyList<CatalogOption> gitHub = CatalogOptions.Of(await EntryAsync("io.github.github/github-mcp-server"), Facts(nodeContained: false));

        Assert.Equal(["remote-1", "local-1", "local-2"], context7.Select(static option => option.Id), StringComparer.Ordinal);
        Assert.Equal(("https://mcp.context7.com/mcp", "Authorization", true), (context7[0].Body.Address, Assert.Single(context7[0].Body.Inputs).Name, context7[0].Body.Inputs[0].Secret));
        McpCatalogOptionBody npm = context7[1].Body;
        Assert.Equal(("npm package @upstash/context7-mcp 4.9.3", "node", true), (npm.Label, npm.Runtime, npm.Supported));
        Assert.Equal([(McpCatalogAccess.Contained, true, true), (McpCatalogAccess.Internet, false, false), (McpCatalogAccess.Full, true, false)], npm.Access.Select(static access => (access.Id, access.Available, access.Recommended)));
        Assert.Contains("no internet", npm.Access[0].Risk, StringComparison.Ordinal);
        Assert.Contains("all your files", npm.Access[2].Risk, StringComparison.Ordinal);
        Assert.Contains("cannot reach the internet", npm.Access[1].Why, StringComparison.Ordinal);
        Assert.False(context7[2].Body.Supported);
        Assert.Contains("MCP bundle", context7[2].Body.Unsupported, StringComparison.Ordinal);
        Assert.Contains("(it says 'latest')", Assert.Single(playwright).Body.Unsupported, StringComparison.Ordinal);
        McpCatalogOptionBody image = gitHub[1].Body;
        Assert.Equal(("ghcr.io/github/github-mcp-server:2.3.0", "docker"), (image.Package, image.Runtime));
        Assert.Equal([false, false, true], image.Access.Select(static access => access.Available));
        Assert.True(image.Access[2].Recommended);
    }

    [Fact]
    public async Task Node_not_yet_open_to_sandboxes_is_said_with_the_folder_to_grant()
    {
        CatalogOption npm = CatalogOptions.Of(await EntryAsync("io.github.upstash/context7"), Facts(nodeContained: false))[1];

        McpCatalogAccessBody contained = npm.Body.Access[0];

        Assert.False(contained.Available);
        Assert.Contains("ag1s toolchain grant \"C:\\Program Files\\nodejs\"", contained.Why, StringComparison.Ordinal);
        Assert.True(npm.Body.Access[2].Recommended);
    }

    [Fact]
    public async Task An_address_is_registered_with_its_keys_in_the_vault_by_reference_and_a_template_filled_in()
    {
        CatalogEntry netdata = await EntryAsync("io.github.netdata/mcp-server");
        CatalogOption remote = CatalogOptions.Of(netdata, Facts(nodeContained: false))[0];

        CatalogRegistration registration = await Adder().PrepareAsync(netdata, remote, "mcp-server", null, Values(("NETDATA_CLOUD_API_TOKEN", "nd-token-0123456789")), Facts(nodeContained: false), Home, before: null, Ct);

        McpHttpBody http = registration.Body.Http!;
        Assert.Equal(("mcp-server", "https://app.netdata.cloud/api/v1/mcp"), (http.Name, http.Endpoint));
        string reference = Assert.Single(registration.Stored);
        Assert.StartsWith("mcp-mcp-server-authorization-", reference, StringComparison.Ordinal);
        Assert.Equal([("Authorization", reference)], http.Headers!.Select(static header => (header.Name, header.Secret)));
        Assert.Equal("Bearer nd-token-0123456789", _secrets.Values["provider/" + reference]);
        CatalogRegistration retry = await Adder().PrepareAsync(netdata, remote, "mcp-server", null, Values(("NETDATA_CLOUD_API_TOKEN", "nd-new-0123456789")), Facts(nodeContained: false), Home, before: null, Ct);
        await Adder().ForgetAsync(retry.Stored);
        Assert.Equal("Bearer nd-token-0123456789", _secrets.Values["provider/" + reference]);
        Assert.Single(_secrets.Values);
        Assert.Empty(_programs.Starts);
    }

    [Fact]
    public async Task A_lost_vault_acknowledgement_does_not_leave_the_pending_key_behind()
    {
        CatalogEntry entry = await EntryAsync("io.github.netdata/mcp-server");
        CatalogOption remote = CatalogOptions.Of(entry, Facts(nodeContained: false))[0];
        _secrets.LoseAcknowledgement = true;
        await Assert.ThrowsAsync<IOException>(() => Adder().PrepareAsync(entry, remote, "lost", null, Values(("NETDATA_CLOUD_API_TOKEN", "nd-token-0123456789")), Facts(nodeContained: false), Home, before: null, Ct));
        Assert.Empty(_secrets.Values);
    }

    [Fact]
    public async Task Rollback_cleans_the_remaining_keys_even_if_one_delete_is_refused()
    {
        CatalogEntry entry = await EntryAsync("io.github.netdata/mcp-server");
        CatalogOption remote = CatalogOptions.Of(entry, Facts(nodeContained: false))[0];
        CatalogRegistration attempt = await Adder().PrepareAsync(entry, remote, "cleanup", null, Values(("NETDATA_CLOUD_API_TOKEN", "nd-token-0123456789")), Facts(nodeContained: false), Home, before: null, Ct);
        _secrets.RefuseDelete = "unavailable";
        Ag1Exception error = await Assert.ThrowsAsync<Ag1Exception>(() => Adder().ForgetAsync(["unavailable", .. attempt.Stored]));
        Assert.Equal(ErrorCodes.VaultFailed, error.Code);
        Assert.Empty(_secrets.Values);
    }

    [Fact]
    public async Task A_needed_key_not_given_is_refused_before_anything_is_stored()
    {
        CatalogEntry skyvern = await EntryAsync("io.github.Skyvern-AI/skyvern");
        CatalogOption remote = CatalogOptions.Of(skyvern, Facts(nodeContained: false))[0];

        McpException refused = await Assert.ThrowsAsync<McpException>(() => Adder().PrepareAsync(skyvern, remote, "skyvern", null, Values(), Facts(nodeContained: false), Home, before: null, Ct));

        Assert.Equal(ErrorCodes.McpRegistrationInvalid, refused.Code);
        Assert.Contains("needs SKYVERN_API_KEY", refused.Message, StringComparison.Ordinal);
        Assert.Empty(_secrets.Values);
    }

    [Fact]
    public async Task A_package_is_installed_once_at_its_exact_version_without_its_scripts_and_runs_in_the_sandbox()
    {
        CatalogEntry context7 = await EntryAsync("io.github.upstash/context7");
        PackageFacts facts = Facts(nodeContained: true);
        CatalogOption npm = CatalogOptions.Of(context7, facts)[1];
        _programs.Script = started => Npm(started, "@upstash/context7-mcp", "dist/index.js");

        CatalogRegistration first = await Adder().PrepareAsync(context7, npm, "context7", null, Values(("CONTEXT7_API_KEY", "c7-key-0123456789")), facts, Home, before: null, Ct);
        CatalogRegistration again = await Adder().PrepareAsync(context7, npm, "context7", McpCatalogAccess.Full, Values(), facts, Home, before: null, Ct);

        FakePrograms.Started install = Assert.Single(_programs.Starts);
        Assert.Equal(facts.Node, install.Executable);
        Assert.Equal(Home, install.Workspace);
        Assert.Equal([facts.NpmCli!, "install", "--prefix", install.Arguments[3], "--no-audit", "--no-fund", "--ignore-scripts", "--save-exact", "--loglevel=error", "@upstash/context7-mcp@4.9.3"], install.Arguments);
        string folder = Path.Combine(facts.Root, "io.github.upstash-context7", "4.9.3");
        Assert.Equal(folder + ".partial", install.Arguments[3]);
        McpStdioBody stdio = first.Body.Stdio!;
        Assert.Equal((facts.Node, "T2", McpCatalogAccess.Contained, folder), (stdio.Executable, stdio.Tier, first.Access, first.Folder));
        Assert.Equal([Path.Combine(folder, "node_modules", "@upstash", "context7-mcp", "dist", "index.js")], stdio.Arguments);
        Assert.StartsWith("mcp-context7-context7_api_key-", stdio.Variables!["CONTEXT7_API_KEY"], StringComparison.Ordinal);
        Assert.Equal(("T4", McpCatalogAccess.Full), (again.Body.Stdio!.Tier, again.Access));
        Assert.True(File.Exists(Path.Combine(folder, "ag1s-package.json")));
        Assert.False(Directory.Exists(folder + ".partial"));
    }

    [Fact]
    public async Task An_npm_server_uses_a_compatible_normal_Node_runtime_named_by_its_engines()
    {
        CatalogEntry context7 = await EntryAsync("io.github.upstash/context7");
        PackageFacts baseFacts = Facts(nodeContained: true);
        string current = baseFacts.Node!;
        const string supported = @"C:\Users\owner\AppData\Local\Programs\nodejs\node.exe";
        PackageFacts facts = baseFacts with
        {
            NodeRuntimes =
            [
                new NodeRuntime(current, new Version(22, 17, 0), baseFacts.NpmCli, Contained: true),
                new NodeRuntime(supported, new Version(24, 24, 0), NpmCli: null, Contained: true),
            ],
        };
        _programs.Script = started => Npm(started, "@upstash/context7-mcp", "dist/index.js", "^22.23.4 || ^24.22.1 || >=26.12.1");

        CatalogRegistration registration = await Adder().PrepareAsync(context7, CatalogOptions.Of(context7, facts)[1], "context7", McpCatalogAccess.Full, Values(), facts, Home, before: null, Ct);

        Assert.Equal(current, Assert.Single(_programs.Starts).Executable);
        Assert.Equal(supported, registration.Body.Stdio!.Executable);
    }

    [Fact]
    public async Task An_npm_server_with_no_compatible_Node_is_not_registered_and_leaves_no_partial_package()
    {
        CatalogEntry context7 = await EntryAsync("io.github.upstash/context7");
        PackageFacts baseFacts = Facts(nodeContained: true);
        PackageFacts facts = baseFacts with
        {
            NodeRuntimes = [new NodeRuntime(baseFacts.Node!, new Version(22, 17, 0), baseFacts.NpmCli, Contained: true)],
        };
        _programs.Script = started => Npm(started, "@upstash/context7-mcp", "dist/index.js", "^22.23.4 || ^24.22.1 || >=26.12.1");

        McpException failure = await Assert.ThrowsAsync<McpException>(() => Adder().PrepareAsync(context7, CatalogOptions.Of(context7, facts)[1], "context7", McpCatalogAccess.Full, Values(), facts, Home, before: null, Ct));

        Assert.Equal(ErrorCodes.McpPackageFailed, failure.Code);
        Assert.Contains("requires Node.js ^22.23.4 || ^24.22.1 || >=26.12.1", failure.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(facts.Root, "io.github.upstash-context7", "4.9.3.partial")));
    }

    [Fact]
    public async Task An_installer_that_fails_leaves_nothing_behind_and_says_what_it_said()
    {
        CatalogEntry context7 = await EntryAsync("io.github.upstash/context7");
        PackageFacts facts = Facts(nodeContained: true);
        _programs.Script = static _ => new FakePrograms.Run(1, string.Empty, "npm error code E404\nnpm error 404 Not Found - GET https://registry.npmjs.org/@upstash%2fcontext7-mcp");

        McpException failed = await Assert.ThrowsAsync<McpException>(() => Adder().PrepareAsync(context7, CatalogOptions.Of(context7, facts)[1], "context7", null, Values(("CONTEXT7_API_KEY", "c7-key-0123456789")), facts, Home, before: null, Ct));

        Assert.Equal(ErrorCodes.McpPackageFailed, failed.Code);
        Assert.Contains("npm failed (exit code 1): npm error code E404", failed.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(facts.Root, "io.github.upstash-context7", "4.9.3.partial")));
        Assert.Empty(_secrets.Values);
    }

    [Fact]
    public async Task A_way_that_cannot_run_here_is_refused_with_its_reason_before_anything_is_installed()
    {
        CatalogEntry context7 = await EntryAsync("io.github.upstash/context7");
        PackageFacts facts = Facts(nodeContained: false);
        CatalogOption npm = CatalogOptions.Of(context7, facts)[1];

        McpException sandbox = await Assert.ThrowsAsync<McpException>(() => Adder().PrepareAsync(context7, npm, "context7", McpCatalogAccess.Contained, Values(), facts, Home, before: null, Ct));
        McpException internet = await Assert.ThrowsAsync<McpException>(() => Adder().PrepareAsync(context7, npm, "context7", McpCatalogAccess.Internet, Values(), facts, Home, before: null, Ct));
        McpException bundle = await Assert.ThrowsAsync<McpException>(() => Adder().PrepareAsync(context7, CatalogOptions.Of(context7, facts)[2], "context7", null, Values(), facts, Home, before: null, Ct));

        Assert.Contains("not open to sandboxes", sandbox.Message, StringComparison.Ordinal);
        Assert.Contains("cannot reach the internet", internet.Message, StringComparison.Ordinal);
        Assert.Contains("MCP bundle", bundle.Message, StringComparison.Ordinal);
        Assert.Empty(_programs.Starts);
    }

    [Fact]
    public async Task An_image_is_fetched_by_its_tag_and_run_by_docker_its_key_passed_by_name_and_never_on_the_command_line()
    {
        CatalogEntry gitHub = await EntryAsync("io.github.github/github-mcp-server");
        PackageFacts facts = Facts(nodeContained: false);

        CatalogRegistration registration = await Adder().PrepareAsync(gitHub, CatalogOptions.Of(gitHub, facts)[1], "github", null, Values(("token", "ghp_0123456789abcdef")), facts, Home, before: null, Ct);

        Assert.Equal(["pull", "ghcr.io/github/github-mcp-server:2.3.0"], Assert.Single(_programs.Starts).Arguments);
        McpStdioBody stdio = registration.Body.Stdio!;
        Assert.Equal((facts.Docker, "T4"), (stdio.Executable, stdio.Tier));
        Assert.Equal(["run", "-i", "--rm", "-p", "127.0.0.1:8085:8085", "-e", "GITHUB_OAUTH_CALLBACK_PORT=8085", "-e", "GITHUB_PERSONAL_ACCESS_TOKEN", "ghcr.io/github/github-mcp-server:2.3.0"], stdio.Arguments);
        Assert.StartsWith("mcp-github-github_personal_access_token-", stdio.Variables!["GITHUB_PERSONAL_ACCESS_TOKEN"], StringComparison.Ordinal);
        Assert.Equal("ghp_0123456789abcdef", _secrets.Values["provider/" + stdio.Variables!["GITHUB_PERSONAL_ACCESS_TOKEN"]]);
        Assert.DoesNotContain(stdio.Arguments, static argument => argument.Contains("ghp_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_its_optional_key_an_image_runs_without_that_setting()
    {
        CatalogEntry gitHub = await EntryAsync("io.github.github/github-mcp-server");
        PackageFacts facts = Facts(nodeContained: false);

        CatalogRegistration registration = await Adder().PrepareAsync(gitHub, CatalogOptions.Of(gitHub, facts)[1], "github", null, Values(), facts, Home, before: null, Ct);

        Assert.Equal(["run", "-i", "--rm", "-p", "127.0.0.1:8085:8085", "-e", "GITHUB_OAUTH_CALLBACK_PORT=8085", "ghcr.io/github/github-mcp-server:2.3.0"], registration.Body.Stdio!.Arguments);
        Assert.Empty(_secrets.Values);
    }

    [Fact]
    public async Task A_configured_name_comes_from_the_entry_and_is_never_one_already_taken()
    {
        CatalogEntry context7 = await EntryAsync("io.github.upstash/context7");
        CatalogEntry gitHub = await EntryAsync("io.github.github/github-mcp-server");

        Assert.Equal("context7", CatalogAdder.NameFor(context7, static _ => false));
        Assert.Equal("context7-2", CatalogAdder.NameFor(context7, static name => string.Equals(name, "context7", StringComparison.Ordinal)));
        Assert.Equal("github-mcp-server", CatalogAdder.NameFor(gitHub, static _ => false));
        Assert.True(Ag1.Domain.Mcp.McpNames.IsServerName(CatalogAdder.NameFor(gitHub, static name => !name.EndsWith("-9", StringComparison.Ordinal))));
    }

    private async Task<CatalogEntry> EntryAsync(string id) => (await new CatalogStore(_folder.Path).FindAsync(id, Ct))!;

    private CatalogAdder Adder() => new(_secrets, new PackageInstaller(_programs), Pending());

    private CatalogPending Pending(params Ag1.Mcp.Trust.McpServerDefinition[] servers) =>
        new(_folder.Path, new byte[32], _secrets, _secrets, _ => Task.FromResult<IReadOnlyList<Ag1.Mcp.Trust.McpServerDefinition>>(servers));

    private PackageFacts Facts(bool nodeContained) => new(
        @"C:\Program Files\nodejs\node.exe",
        @"C:\Program Files\nodejs\node_modules\npm\bin\npm-cli.js",
        @"C:\Users\owner\.local\bin\uv.exe",
        @"C:\Program Files\Docker\Docker\resources\bin\docker.exe",
        nodeContained,
        Path.Combine(_folder.Path, "packages"),
        RootContained: true);

    /// <summary>npm as it installs a package: its <c>package.json</c> naming its program, and the program, under the prefix.</summary>
    private static FakePrograms.Run Npm(FakePrograms.Started started, string identifier, string bin, string? engine = null)
    {
        string prefix = started.Arguments[3];
        string package = Path.Combine([prefix, "node_modules", .. identifier.Split('/')]);
        Directory.CreateDirectory(Path.Combine(package, Path.GetDirectoryName(bin)!));
        string engines = engine is null ? string.Empty : ",\"engines\":{\"node\":\"" + engine + "\"}";
        File.WriteAllText(Path.Combine(package, "package.json"), "{\"name\":\"" + identifier + "\",\"bin\":{\"context7-mcp\":\"" + bin + "\"}" + engines + "}");
        File.WriteAllText(Path.Combine(package, bin), "console.log('hi')");
        File.WriteAllText(Path.Combine(prefix, "package-lock.json"), "{\"lockfileVersion\":3}");
        return new FakePrograms.Run(0, string.Empty, string.Empty);
    }

    private static Dictionary<string, string> Values(params (string Name, string Value)[] values) =>
        values.ToDictionary(static value => value.Name, static value => value.Value, StringComparer.Ordinal);
}
