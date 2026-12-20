using Ag1.Domain.Containment;
using Ag1.Security.Windows.Grants;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The variables that let toolchains work in a container (audit 2026-12-02, T1, T2, T16 and "git works"), measured in
/// containers rather than assumed. A container has an empty profile, no network and no named pipes of its own outside its
/// namespace, so: first-run experiences, telemetry, update checks and audits are off; every cache and home is in scratch;
/// build servers are not started (they cannot be reached in a container and every call ends them anyway); a granted
/// package cache is read in place where its ecosystem reads one; and git reads only the configuration the Host wrote.
/// </summary>
internal static class ToolchainVariables
{
    /// <summary>Every name this class may set: the launch's added variables may not replace one (they are allowlisted).</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        "DOTNET_CLI_HOME", "DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE", "DOTNET_GENERATE_ASPNET_CERTIFICATE",
        "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE", "NUGET_FALLBACK_PACKAGES", "NuGetAudit", "MSBUILDDISABLENODEREUSE",
        "MSBUILDUSESERVER", "DOTNET_CLI_USE_MSBUILD_SERVER", "UseSharedCompilation", "NODE_OPTIONS", "NODE_DISABLE_COMPILE_CACHE", "npm_config_cache", "npm_config_prefer_offline", "npm_config_update_notifier", "npm_config_fund", "npm_config_audit",
        "PIP_DISABLE_PIP_VERSION_CHECK", "PIP_NO_INPUT", "PYTHONIOENCODING", "GIT_CONFIG_NOSYSTEM", "GIT_CONFIG_GLOBAL", "GIT_TERMINAL_PROMPT", "GIT_CEILING_DIRECTORIES",
        "GCM_INTERACTIVE", "GOPATH", "GOCACHE", "GOMODCACHE", "GOPROXY", "GOTOOLCHAIN", "GOTELEMETRY", "CARGO_HOME", "CARGO_NET_OFFLINE", "RUSTUP_HOME",
    ];

    /// <summary>
    /// The variables for a launch with <paramref name="scratch"/>, the active <paramref name="toolchains"/> and the workspace at
    /// <paramref name="workspaceRoot"/>; commits carry <paramref name="identity"/> where the user's own configuration names none.
    /// </summary>
    public static IReadOnlyDictionary<string, string> For(ScratchDirectories scratch, IReadOnlyList<ToolchainGrant> toolchains, string workspaceRoot, GitIdentity? identity = null)
    {
        ILookup<ToolchainRole, string> caches = toolchains.ToLookup(static grant => ToolchainLayout.RoleOf(grant.Path), static grant => grant.Path);
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // .NET: no first run, telemetry, certificate or workload check; no build server, since a container cannot
            // create the named pipe one listens on (measured: MSBuild nodes and the compiler server are refused).
            ["DOTNET_CLI_HOME"] = scratch.Profile,
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false",
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false",
            ["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "1",
            ["NuGetAudit"] = "false",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["MSBUILDUSESERVER"] = "0",
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
            ["UseSharedCompilation"] = "false",

            // Node resolves a script's real path by asking for the attributes of every folder above it, and the volume root and
            // the profiles folder answer no container (audit 2026-12-02, W; measured: "EPERM: operation not permitted, lstat
            // 'C:\\'"). With these it takes the path it was given, and runs the script.
            ["NODE_OPTIONS"] = "--preserve-symlinks --preserve-symlinks-main",
            // npm enables the Node module cache on startup. It is optional and its directory
            // lookup can stall inside an AppContainer before the command has even started.
            ["NODE_DISABLE_COMPILE_CACHE"] = "1",

            // npm and pip: no update notices, funding or audit requests, no prompts.
            ["npm_config_update_notifier"] = "false",
            ["npm_config_fund"] = "false",
            ["npm_config_audit"] = "false",
            ["PIP_DISABLE_PIP_VERSION_CHECK"] = "1",
            ["PIP_NO_INPUT"] = "1",
            ["PYTHONIOENCODING"] = "utf-8",

            // git: only the Host's configuration, never a prompt.
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = ContainedGitConfig.Write(scratch.Root, workspaceRoot, identity),
            ["GIT_TERMINAL_PROMPT"] = "0",

            // A container cannot see the directories above the workspace or its scratch directory; git looking for a
            // repository there stops at them rather than failing on the first it cannot read (measured: "failed to stat").
            ["GIT_CEILING_DIRECTORIES"] = string.Join(';', new[] { Path.GetDirectoryName(workspaceRoot), Path.GetDirectoryName(scratch.Root) }.OfType<string>()),
            ["GCM_INTERACTIVE"] = "never",

            // Go and Cargo: homes and build caches in scratch, no network, no toolchain download.
            ["GOPATH"] = Path.Combine(scratch.Root, "go"),
            ["GOCACHE"] = Path.Combine(scratch.Root, "go-build"),
            ["GOPROXY"] = "off",
            ["GOTOOLCHAIN"] = "local",
            ["GOTELEMETRY"] = "off",
            ["CARGO_HOME"] = Path.Combine(scratch.Root, "cargo"),
            ["CARGO_NET_OFFLINE"] = "true",
        };

        // Granted package caches, read in place and never written: NuGet's as fallback folders beside the global packages
        // folder in scratch, npm's as its cache preferring what it holds, Go's as its module cache (which Go keeps read-only).
        if (caches[ToolchainRole.NuGetPackages].Any())
        {
            variables["NUGET_FALLBACK_PACKAGES"] = string.Join(';', caches[ToolchainRole.NuGetPackages]);
        }

        if (caches[ToolchainRole.NpmCache].FirstOrDefault() is { } npm)
        {
            variables["npm_config_cache"] = npm;
            variables["npm_config_prefer_offline"] = "true";
        }

        if (caches[ToolchainRole.RustupHome].FirstOrDefault() is { } rustup)
        {
            variables["RUSTUP_HOME"] = rustup;
        }

        variables["GOMODCACHE"] = caches[ToolchainRole.GoModules].FirstOrDefault() ?? Path.Combine(scratch.Root, "go", "pkg", "mod");
        return variables;
    }
}
