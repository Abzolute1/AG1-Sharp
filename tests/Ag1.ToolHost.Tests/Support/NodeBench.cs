using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>
/// A workspace, a copy of one Node build from <c>artifacts\dev-toolchains</c> granted as a toolchain, and a tool host in a tier
/// (2026-12-10). With <c>whole</c> the build's whole folder is copied, npm with it, and <c>npm.cmd</c> is pinned for a check.
/// </summary>
internal sealed class NodeBench : IAsyncDisposable
{
    /// <summary>The ordinary release the run used: Node 22.17.0 with libuv 1.51.0.</summary>
    public const string Ordinary = "nodejs";

    private readonly WorkspaceGrant _grant;
    private readonly string _node;
    private ContainedToolHost? _toolHost;

    private NodeBench(WorkspaceGrant grant, string node)
    {
        _grant = grant;
        _node = node;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A bench in <paramref name="fixture"/>, which the caller keeps and disposes after it.</summary>
    public static async Task<NodeBench> CreateAsync(ContainmentFixture fixture, string build, ContainmentTier tier, bool whole = false)
    {
        string source = Path.Combine(DevToolchains(), build);
        Assert.SkipUnless(File.Exists(Path.Combine(source, "node.exe")), $"The Node build '{build}' is not in artifacts\\dev-toolchains on this machine.");
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string node = fixture.NewDirectory("node");
        if (whole)
        {
            Copy(source, node);
        }
        else
        {
            File.Copy(Path.Combine(source, "node.exe"), Path.Combine(node, "node.exe"));
        }

        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, node, Ct);
        var bench = new NodeBench(grant, node);
        IReadOnlyList<InterpreterIdentity> interpreters = whole
            ? [.. ToolBench.Interpreters, ToolBench.Identify("program:npm.cmd", Path.Combine(node, "npm.cmd"))]
            : ToolBench.Interpreters;
        bench._toolHost = await ContainedToolHost.StartAsync(fixture, grant, tier, interpreters);
        return bench;
    }

    /// <summary>The workspace's folder.</summary>
    public string Root => _grant.RootPath;

    public Task WriteAsync(string relativePath, string content)
    {
        string path = Path.Combine(_grant.RootPath, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return File.WriteAllTextAsync(path, content, Ct);
    }

    /// <summary>Runs <paramref name="command"/> with the shell tool, through cmd unless <paramref name="shell"/> names another.</summary>
    public Task<ToolRun> ShellAsync(string command, int timeoutMs, string shell = "cmd")
    {
        string json = System.Text.Json.JsonSerializer.Serialize(command, StringJson.Default.String);
        return _toolHost!.Host.ExecuteAsync("shell", "{\"command\":" + json + ",\"shell\":\"" + shell + "\"}", timeoutMs);
    }

    /// <summary>Runs the node verifier's test as the check tool does: <c>npm.cmd test --silent</c> through the pinned cmd.</summary>
    public Task<ToolRun> CheckTestAsync(int timeoutMs) =>
        _toolHost!.Host.ExecuteAsync("check", """{"verifier":"node","kind":"test","program":"npm.cmd","arguments":["test","--silent"]}""", timeoutMs);

    /// <summary>
    /// Runs the node verifier's strength check as the Kernel sends it (2026-12-10): the test's command line, the node profile's protected
    /// globs, and <paramref name="focus"/> as the goal's own writes.
    /// </summary>
    public Task<ToolRun> CheckStrengthAsync(int timeoutMs, params string[] focus) => StrengthAsync(timeoutMs, null, focus);

    /// <summary>A strength check as <see cref="CheckStrengthAsync"/> runs it, sent <paramref name="skill"/> as the Kernel sends the skill the session's model is given.</summary>
    public Task<ToolRun> CheckStrengthNamingAsync(int timeoutMs, string skill, params string[] focus) => StrengthAsync(timeoutMs, skill, focus);

    private Task<ToolRun> StrengthAsync(int timeoutMs, string? skill, string[] focus)
    {
        string files = string.Join(",", focus.Select(static path => System.Text.Json.JsonSerializer.Serialize(path, StringJson.Default.String)));
        return _toolHost!.Host.ExecuteAsync(
            "check",
            """{"verifier":"node","kind":"strength","program":"npm.cmd","arguments":["test","--silent"],"focus":[""" + files
                + """],"protect":["**/*.test.*","**/*.spec.*","**/__tests__/**","package.json","**/package.json"]"""
                + (skill is null ? string.Empty : ",\"skill\":" + System.Text.Json.JsonSerializer.Serialize(skill, StringJson.Default.String)) + "}",
            timeoutMs);
    }

    /// <summary>Runs a script of the workspace with the same node.exe, in no container and with no preload; returns its output.</summary>
    public async Task<string> OutsideAsync(string script) => (await OutsideRunAsync(script)).Output;

    /// <summary>
    /// Runs the same node.exe with <paramref name="arguments"/> in the workspace, in no container and with no preload; returns its
    /// exit code and its standard output followed by its standard error.
    /// </summary>
    public async Task<(int ExitCode, string Output)> OutsideRunAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(_node, "node.exe"), arguments)
        {
            WorkingDirectory = _grant.RootPath,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment.Remove("NODE_OPTIONS");
        start.Environment.Remove("NODE_TEST_CONTEXT");
        start.Environment["PATH"] = _node + ";" + Environment.GetEnvironmentVariable("PATH");
        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> error = process.StandardError.ReadToEndAsync(Ct);
        string output = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return (process.ExitCode, output + await error);
    }

    public async ValueTask DisposeAsync()
    {
        if (_toolHost is not null)
        {
            await _toolHost.DisposeAsync();
        }
    }

    private static void Copy(string from, string to)
    {
        foreach (string directory in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
        }

        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
    }

    private static string DevToolchains()
    {
        for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            string candidate = Path.Combine(at.FullName, "artifacts", "dev-toolchains");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "artifacts", "dev-toolchains");
    }
}
