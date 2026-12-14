using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;

namespace Ag1.ToolHost.Tools.GitWire;

/// <summary>
/// <c>gitwire</c>'s <c>incoming</c> (GitHub stage 2), in tier T2: the pack the Host fetched, and the file beside it naming GitHub's branches,
/// both in this container's scratch folder under the name the Kernel chose, taken into the folder's repository. <c>fetch</c> moves
/// <c>origin</c>'s branches; <c>pull</c> then moves the current branch forward to its <c>origin</c> branch, only when nothing of its own
/// would be lost; <c>clone</c> makes the repository first, names <c>origin</c>, and checks out the default branch. Both files are deleted.
/// </summary>
internal sealed class GitWireIncoming(GitRun run, string directory)
{
    private static readonly System.Buffers.SearchValues<char> Hex = System.Buffers.SearchValues.Create("0123456789abcdef");

    /// <summary>The name a fetch's files have: <c>ag1-fetch-</c> and 32 hex digits.</summary>
    public static bool IsPackName(string? name) =>
        name is { Length: 42 } && name.StartsWith("ag1-fetch-", StringComparison.Ordinal) && !name.AsSpan(10).ContainsAnyExcept(Hex);

    /// <summary>
    /// This container's scratch folder, where the Host writes a fetch's files: the folder of its profile folder (USERPROFILE), named
    /// <c>scratch-</c> and the container's name; null outside a container's scratch, where nothing is taken in.
    /// </summary>
    public static string? Scratch()
    {
        string? folder = Path.GetDirectoryName(Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty);
        return folder is not null && Path.GetFileName(folder).StartsWith("scratch-", StringComparison.Ordinal) ? folder : null;
    }

    public async Task<ToolOutcome> RunAsync(JsonElement call, string? scratchFolder, CancellationToken cancellationToken)
    {
        string mode = GitWireTool.Text(call, "mode") ?? string.Empty;
        string? name = GitWireTool.Text(call, "name");
        string? repository = GitWireTool.Text(call, "repository");
        if (mode is not ("fetch" or "pull" or "clone") || !IsPackName(name) || repository is null || !repository.Contains('/', StringComparison.Ordinal))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "gitwire incoming takes a mode, a fetch's name and the repository.");
        }

        string scratch = scratchFolder ?? throw new ToolException(ErrorCodes.GitHubGitFailed, "What a fetch brought is taken in only inside the sandbox for changes; nothing was changed.");
        string pack = Path.Combine(scratch, name + ".pack");
        string heads = Path.Combine(scratch, name + ".heads");
        try
        {
            return await TakeAsync(mode, repository, pack, heads, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(pack);
            File.Delete(heads);
        }
    }

    private async Task<ToolOutcome> TakeAsync(string mode, string repository, string pack, string headsFile, CancellationToken cancellationToken)
    {
        (Dictionary<string, string> heads, string? defaultBranch) = ReadHeads(headsFile);
        var said = new StringBuilder();
        if (string.Equals(mode, "clone", StringComparison.Ordinal))
        {
            if (Directory.Exists(Path.Combine(directory, ".git")) || File.Exists(Path.Combine(directory, ".git")))
            {
                throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "This folder is a git repository already; clone into a folder that is not one.");
            }

            string branch = defaultBranch ?? heads.Keys.FirstOrDefault() ?? "main";
            await run.TextAsync(["init", "-q", "-b", branch], "git could not make the repository.", cancellationToken).ConfigureAwait(false);
            await run.TextAsync(["remote", "add", "origin", "https://github.com/" + repository + ".git"], "git could not name origin.", cancellationToken).ConfigureAwait(false);
        }

        if (File.Exists(pack))
        {
            await run.TextAsync(["index-pack", "--stdin", "--fix-thin"], "git could not take in what was fetched.", cancellationToken, pack).ConfigureAwait(false);
        }

        if (heads.Count > 0)
        {
            string updates = Path.Combine(Path.GetDirectoryName(pack)!, Path.GetFileNameWithoutExtension(pack) + ".refs");
            await File.WriteAllTextAsync(updates, string.Concat(heads.Select(static head => $"update refs/remotes/origin/{head.Key} {head.Value}\n")), cancellationToken).ConfigureAwait(false);
            try
            {
                await run.TextAsync(["update-ref", "--stdin"], "git could not move origin's branches.", cancellationToken, updates).ConfigureAwait(false);
            }
            finally
            {
                File.Delete(updates);
            }
        }

        said.Append(CultureInfo.InvariantCulture, $"Fetched {heads.Count} {(heads.Count == 1 ? "branch" : "branches")} of {repository} into origin.\n");
        switch (mode)
        {
            case "clone":
                string branch = defaultBranch ?? heads.Keys.First();
                await run.TextAsync(["checkout", "-q", "-B", branch, "refs/remotes/origin/" + branch], "git could not check out " + branch + ".", cancellationToken).ConfigureAwait(false);
                await run.TextAsync(["branch", "-q", "--set-upstream-to=origin/" + branch, branch], "git could not set the branch's upstream.", cancellationToken).ConfigureAwait(false);
                said.Append("Cloned ").Append(repository).Append(" into this folder, on ").Append(branch).Append(". It is this chat's repository now: push, pull and fetch need no owner or repo.\n");
                break;
            case "pull":
                await PullAsync(heads, said, cancellationToken).ConfigureAwait(false);
                break;
            default:
                break;
        }

        EffectCertainty effect = string.Equals(mode, "fetch", StringComparison.Ordinal) ? EffectCertainty.None : EffectCertainty.Committed;
        return new ToolOutcome(ToolStatus.Succeeded, effect, GitWireTool.Data(writer =>
        {
            writer.WriteString("source", "web:github");
            writer.WriteString("text", said.ToString());
        }));
    }

    /// <summary>The current branch moved forward to its <c>origin</c> branch, when that only adds commits.</summary>
    private async Task PullAsync(Dictionary<string, string> heads, StringBuilder said, CancellationToken cancellationToken)
    {
        string branch = await GitWireTool.CurrentBranchAsync(run, cancellationToken).ConfigureAwait(false);
        if (!heads.ContainsKey(branch))
        {
            said.Append("GitHub has no branch ").Append(branch).Append(", so the folder's branch was left as it was.\n");
            return;
        }

        (int exit, byte[] output) = await run.RunAsync(["merge", "--ff-only", "-q", "refs/remotes/origin/" + branch], 4 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
        string text = Encoding.UTF8.GetString(output).Trim();
        said.Append(exit == 0
            ? $"Moved {branch} forward to origin/{branch}.\n"
            : $"{branch} has commits origin/{branch} does not, so it was not moved: merge or rebase with the shell, then push. git said: {GitRun.Last(text)}\n");
    }

    /// <summary>GitHub's branches as the Host wrote them: <c>sha branch</c> lines, and <c>default branch</c>.</summary>
    private static (Dictionary<string, string> Heads, string? Default) ReadHeads(string path)
    {
        var heads = new Dictionary<string, string>(StringComparer.Ordinal);
        string? defaultBranch = null;
        foreach (string line in File.ReadAllLines(path))
        {
            string[] parts = line.Split(' ', 2);
            if (parts.Length != 2 || !GitBranchName.IsValid(parts[1]))
            {
                continue;
            }

            if (string.Equals(parts[0], "default", StringComparison.Ordinal))
            {
                defaultBranch = parts[1];
            }
            else if (GitCommits.IsId(parts[0]))
            {
                heads[parts[1]] = parts[0];
            }
        }

        return (heads, defaultBranch);
    }
}
