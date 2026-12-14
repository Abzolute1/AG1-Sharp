using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;
using Ag1.Tools.Git;

namespace Ag1.ToolHost.Tools.GitWire;

/// <summary>
/// <c>gitwire</c> (GitHub stage 2): the git half of the <c>github</c> tool's push, fetch, pull and clone, run by the Kernel and never offered
/// to the model, inside the tool host's container with the pinned <c>git.exe</c>. Git outside the container never runs: the Host speaks git's
/// exchange with github.com itself. <c>outgoing</c> (T1) reads what a push sends: the branch, its commit, the commits GitHub does not have
/// as their raw bytes (stream <c>commits</c>, which the Host checks against their names) and the bundle of them (stream <c>pack</c>), and the
/// files they change. <c>incoming</c> (T2) takes a pack the Host fetched into this container's scratch folder into the repository, moves
/// <c>origin</c>'s branches, and for a pull moves the current branch forward, for a clone checks out the default branch.
/// </summary>
/// <param name="scratch">This container's scratch folder, where a fetch's files are; <see cref="GitWireIncoming.Scratch"/> unless a test names one.</param>
internal sealed class GitWireTool(Func<string?>? scratch = null) : ITool
{
    /// <summary>The tool's name (the Kernel's <c>KernelTools.GitWire</c>).</summary>
    public const string ToolName = "gitwire";

    /// <summary>The most files a push names.</summary>
    public const int MaxFiles = 200;

    public string Name => ToolName;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);
        JsonElement call = document.RootElement;
        InterpreterIdentity git = context.Config.Interpreters.FirstOrDefault(static candidate => string.Equals(candidate.Shell, GitCommand.PinnedName, StringComparison.Ordinal))
            ?? throw new ToolException(ErrorCodes.VerifierUnavailable, "git.exe is not pinned for this session; it is in no granted toolchain.");
        string directory = context.Workspace.DirectoryPath(null);
        using (Security.Windows.Launching.PinnedExecutable held = RepoTool.Hold(git))
        {
            var run = new GitRun(held.Path, directory);
            return Text(call, "op") switch
            {
                "outgoing" => await OutgoingAsync(context, run, Text(call, "branch"), cancellationToken).ConfigureAwait(false),
                "haves" => await HavesAsync(run, cancellationToken).ConfigureAwait(false),
                "incoming" => await new GitWireIncoming(run, directory).RunAsync(call, (scratch ?? GitWireIncoming.Scratch)(), cancellationToken).ConfigureAwait(false),
                _ => throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "gitwire's op is outgoing or incoming."),
            };
        }
    }

    /// <summary>What a push of <paramref name="branch"/> (the current branch when null) sends.</summary>
    private static async Task<ToolOutcome> OutgoingAsync(ToolContext context, GitRun run, string? branch, CancellationToken cancellationToken)
    {
        branch ??= await CurrentBranchAsync(run, cancellationToken).ConfigureAwait(false);
        if (!GitBranchName.IsValid(branch))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"'{branch}' is not a branch name git allows.");
        }

        string head = await run.TextAsync(["rev-parse", "--verify", "-q", "refs/heads/" + branch + "^{commit}"], $"This folder has no branch {branch}.", cancellationToken).ConfigureAwait(false);
        string[] remotes = (await run.TextAsync(["for-each-ref", "--format=%(objectname)", "refs/remotes/origin/"], "git could not list origin's branches.", cancellationToken).ConfigureAwait(false))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(GitCommits.IsId).Distinct(StringComparer.Ordinal).ToArray();
        string[] not = remotes.Length == 0 ? [] : ["--not", .. remotes];
        string[] ids = (await run.TextAsync(["rev-list", "--max-count=" + GitCommits.MaxRead, head, .. not], "git could not list the commits to push.", cancellationToken).ConfigureAwait(false))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(GitCommits.IsId).ToArray();

        // The commits' own bytes, which the Host hashes against their names.
        string list = Path.Combine(Path.GetTempPath(), "ag1-push-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)));
        await File.WriteAllTextAsync(list, string.Join('\n', ids) + "\n", cancellationToken).ConfigureAwait(false);
        string[] files;
        try
        {
            (int exit, byte[] raw) = await run.RunAsync(["cat-file", "--batch"], 64L * 1024 * 1024, cancellationToken, list).ConfigureAwait(false);
            if (exit != 0)
            {
                throw new ToolException(ErrorCodes.GitHubGitFailed, "git could not read the commits to push.");
            }

            await context.Output.WriteAsync("commits", raw, cancellationToken).ConfigureAwait(false);
            files = ids.Length == 0 ? [] : (await run.TextAsync(["log", "--format=", "--name-only", "--no-renames", "--max-count=" + GitCommits.MaxRead, head, .. not], "git could not list the files changed.", cancellationToken).ConfigureAwait(false))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToArray();
            if (ids.Length > 0)
            {
                await BundleAsync(context, run, branch, not, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            File.Delete(list);
        }

        return new ToolOutcome(ToolStatus.Succeeded, Domain.StateMachines.EffectCertainty.None, Data(writer =>
        {
            writer.WriteString("branch", branch);
            writer.WriteString("head", head);
            writer.WriteNumber("commits", ids.Length);
            writer.WriteNumber("files", files.Length);
            writer.WriteStartArray("changed");
            foreach (string file in files.Take(MaxFiles))
            {
                writer.WriteStringValue(file);
            }

            writer.WriteEndArray();
        }));
    }

    /// <summary>The bundle of the branch's commits GitHub does not have, as the stream <c>pack</c>; the Host reads the pack out of it.</summary>
    private static async Task BundleAsync(ToolContext context, GitRun run, string branch, string[] not, CancellationToken cancellationToken)
    {
        string bundle = Path.Combine(Path.GetTempPath(), "ag1-push-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)) + ".bundle");
        try
        {
            await run.TextAsync(["bundle", "create", "-q", bundle, "refs/heads/" + branch, .. not], "git could not pack the commits to push.", cancellationToken).ConfigureAwait(false);
            await using FileStream file = File.OpenRead(bundle);
            byte[] chunk = new byte[256 * 1024];
            int read;
            while ((read = await file.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await context.Output.WriteAsync("pack", chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            File.Delete(bundle);
        }
    }

    /// <summary>The commits the folder's branches and its copies of GitHub's hold, which a fetch tells GitHub it has.</summary>
    private static async Task<ToolOutcome> HavesAsync(GitRun run, CancellationToken cancellationToken)
    {
        string[] haves = (await run.TextAsync(["for-each-ref", "--count=256", "--sort=-committerdate", "--format=%(objectname)", "refs/heads/", "refs/remotes/origin/"], "This folder is not a git repository: clone into it first.", cancellationToken).ConfigureAwait(false))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(GitCommits.IsId).Distinct(StringComparer.Ordinal).ToArray();
        return new ToolOutcome(ToolStatus.Succeeded, Domain.StateMachines.EffectCertainty.None, Data(writer =>
        {
            writer.WriteStartArray("haves");
            foreach (string have in haves)
            {
                writer.WriteStringValue(have);
            }

            writer.WriteEndArray();
        }));
    }

    /// <summary>The branch the folder is on.</summary>
    internal static Task<string> CurrentBranchAsync(GitRun run, CancellationToken cancellationToken) =>
        run.TextAsync(["symbolic-ref", "-q", "--short", "HEAD"], "This folder is on no branch (its HEAD is detached): name the branch.", cancellationToken);

    internal static JsonElement Data(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    internal static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
