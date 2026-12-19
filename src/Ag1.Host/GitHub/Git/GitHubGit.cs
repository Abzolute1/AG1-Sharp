using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Providers;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// Pushes and fetches through <see cref="GitHubWire"/> (GitHub stage 2). A push is one ref update the Host writes itself:
/// <c>old new refs/heads/branch</c>, with <c>old</c> the value GitHub just advertised, so it is a compare-and-swap; never a deletion, never
/// a tag, never another ref. Unless forced (and the table allows that, never on the default branch), it is sent only when the Host has
/// proven, from the commits' own bytes and where needed from GitHub's comparison, that it only adds commits on top of what the branch holds.
/// A fetch asks for the branches' commits and writes the pack, unread, where the container takes it in.
/// </summary>
internal sealed partial class GitHubGit(GitHubWire wire, GitHubClient client, GitHubKnown known)
{
    /// <summary>The largest pack a push sends.</summary>
    public const int MaxPushBytes = 100 * 1024 * 1024;

    /// <summary>The largest pack a fetch takes.</summary>
    public const long MaxFetchBytes = 1024L * 1024 * 1024;

    /// <summary>The most commits a fetch tells GitHub the folder has.</summary>
    public const int MaxHaves = 256;

    private const string Agent = "agent=ag1s";
    private static readonly SearchValues<char> Hex = SearchValues.Create("0123456789abcdef");
    private static readonly string[] PushCapabilities = ["report-status", "side-band-64k", "quiet"];
    private static readonly string[] FetchCapabilities = ["side-band-64k", "ofs-delta", "no-progress"];

    /// <summary>The repository's default branch as GitHub names it, read once and kept; null when it could not be read.</summary>
    public Task<string?> DefaultBranchAsync(string repository, CancellationToken cancellationToken) =>
        DefaultBranchAsync(wire.Account, repository, cancellationToken);

    private async Task<string?> DefaultBranchAsync(int account, string repository, CancellationToken cancellationToken)
    {
        wire.RequireAccount(account);
        if (known.DefaultBranch(repository) is { } kept)
        {
            return kept;
        }

        GitHubAnswer answer = await client.SendAsync("GET", Repos(repository), Domain.GitHub.GitHubRequest.Json, null, GitHubActionClass.Read, repository, cancellationToken, account).ConfigureAwait(false);
        if (!answer.Succeeded || answer.Truncated)
        {
            return null;
        }

        using var document = System.Text.Json.JsonDocument.Parse(answer.Body);
        if (document.RootElement.TryGetProperty("default_branch", out System.Text.Json.JsonElement name) && name.GetString() is { Length: > 0 } branch)
        {
            wire.RequireAccount(account);
            known.SawDefault(account, repository, branch);
            if (document.RootElement.TryGetProperty("private", out System.Text.Json.JsonElement hidden) && hidden.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
            {
                known.Saw(account, repository, hidden.GetBoolean());
            }

            return branch;
        }

        return null;
    }

    /// <summary>
    /// Pushes <paramref name="order"/>. <paramref name="table"/> is asked with the push's facts as GitHub states them (the branch's default
    /// state from GitHub's own answer) and refuses before anything is sent.
    /// </summary>
    /// <exception cref="Ag1Exception">Refused before anything was sent, or the exchange failed.</exception>
    public async Task<GitHubPushed> PushAsync(GitHubPushOrder order, Func<GitHubPush, GitHubVerdict> table, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        int account = wire.Account;
        ArgumentNullException.ThrowIfNull(table);
        if (!GitBranchName.IsValid(order.Branch) || !GitCommits.IsId(order.Commit))
        {
            throw new Ag1Exception(ErrorCodes.GitHubPushRefused, "A push names one branch and the commit it is to hold; nothing was sent.");
        }

        if (order.Pack.Length > MaxPushBytes)
        {
            throw new Ag1Exception(ErrorCodes.GitHubPushRefused, "This push is larger than 100 MB, more than AG1 Sharp sends in one push; nothing was sent. Push it yourself, or push fewer commits at a time.");
        }

        ReadOnlyMemory<byte> pack;
        try
        {
            pack = GitBundle.PackOf(order.Pack);
        }
        catch (InvalidDataException unreadable)
        {
            throw new Ag1Exception(ErrorCodes.GitHubPushRefused, "What the folder's git gave to push is not a git bundle (" + unreadable.Message.TrimEnd('.') + "); nothing was sent.", unreadable);
        }

        string? defaultBranch = await DefaultBranchAsync(account, order.Repository, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.GitHubGitFailed, $"GitHub did not say which branch of {order.Repository} is its default, so nothing was pushed. Try again.");
        GitAdvertisement remote;
        await using (EgressResponse advertised = await wire.AdvertiseAsync(account, order.Repository, GitHubWire.ReceivePack, cancellationToken).ConfigureAwait(false))
        {
            remote = await ReadAdvertisementAsync(advertised.Body, GitHubWire.ReceivePack, cancellationToken).ConfigureAwait(false);
        }

        wire.RequireAccount(account);
        string? old = remote.Heads.GetValueOrDefault(order.Branch);
        bool isDefault = string.Equals(order.Branch, defaultBranch, StringComparison.Ordinal);
        Dictionary<string, GitCommit> commits = Verified(order.Commits);
        string link = "https://github.com/" + order.Repository + "/tree/" + string.Join('/', order.Branch.Split('/').Select(Uri.EscapeDataString));
        if (string.Equals(old, order.Commit, StringComparison.Ordinal))
        {
            return new GitHubPushed(true, $"{order.Branch} on GitHub already holds {Short(order.Commit)}; there was nothing to push.", order.Repository, order.Branch, old, order.Commit, link, 0);
        }

        // A push that only adds commits is no force, whatever was asked; one that would remove commits is a force, refused unless asked.
        bool addsOnly = old is null || await AddsOnlyAsync(account, order, old, commits, cancellationToken).ConfigureAwait(false);
        bool forced = order.Forced && !addsOnly;
        wire.RequireAccount(account);
        GitHubVerdict verdict = table(new GitHubPush(order.Branch, isDefault, forced));
        if (verdict.Outcome == GitHubOutcome.Refuse)
        {
            throw new Ag1Exception(ErrorCodes.GitHubAccessDenied, verdict.Sentence);
        }

        if (!addsOnly && !order.Forced)
        {
            throw new Ag1Exception(ErrorCodes.GitHubPushRefused, $"{order.Branch} on GitHub has commits this folder's branch does not have, so the push would remove them; nothing was sent. Fetch or pull, then push again.");
        }

        byte[] request = Request(old ?? GitCommits.Zero, order.Commit, order.Branch, remote.Capabilities, pack.Span);
        await client.PaceAsync(cancellationToken).ConfigureAwait(false);
        (string? reason, string said) = await SendPushAsync(account, order.Repository, request, order.Branch, cancellationToken).ConfigureAwait(false);
        int count = commits.Count;
        if (reason is null)
        {
            string what = old is null ? $"Created {order.Branch} on GitHub at {Short(order.Commit)}" : $"Pushed {order.Branch}{(forced ? " (forced)" : string.Empty)}: {Short(old)} to {Short(order.Commit)}";
            return new GitHubPushed(true, what + ". " + link, order.Repository, order.Branch, old, order.Commit, link, count);
        }

        return new GitHubPushed(false, GitPushWords.Refused(order.Repository, order.Branch, reason, said), order.Repository, order.Branch, old, order.Commit, link, count);
    }

    /// <summary>
    /// Fetches <paramref name="order"/>'s branches into a new file in <paramref name="inbox"/>, a folder the container can read.
    /// </summary>
    /// <exception cref="Ag1Exception">The exchange failed, GitHub's answer was not a pack, or the pack is larger than AG1 Sharp takes.</exception>
    public async Task<GitHubFetched> FetchAsync(GitHubFetchOrder order, string inbox, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        int account = wire.Account;
        GitAdvertisement remote;
        await using (EgressResponse advertised = await wire.AdvertiseAsync(account, order.Repository, GitHubWire.UploadPack, cancellationToken).ConfigureAwait(false))
        {
            remote = await ReadAdvertisementAsync(advertised.Body, GitHubWire.UploadPack, cancellationToken).ConfigureAwait(false);
        }

        wire.RequireAccount(account);
        if (remote.DefaultBranch is { } named)
        {
            known.SawDefault(account, order.Repository, named);
        }

        Dictionary<string, string> heads = order.Branch is null
            ? new Dictionary<string, string>(remote.Heads, StringComparer.Ordinal)
            : remote.Heads.Where(head => string.Equals(head.Key, order.Branch, StringComparison.Ordinal)).ToDictionary(StringComparer.Ordinal);
        if (order.Branch is not null && heads.Count == 0)
        {
            throw new Ag1Exception(ErrorCodes.GitHubGitFailed, $"{order.Repository} has no branch {order.Branch} on GitHub.");
        }

        if (order.Name is not { Length: 42 } || !order.Name.StartsWith("ag1-fetch-", StringComparison.Ordinal) || order.Name.AsSpan(10).ContainsAnyExcept(Hex))
        {
            throw new Ag1Exception(ErrorCodes.GitHubGitFailed, "A fetch's files are named ag1-fetch- and 32 hex digits; nothing was fetched.");
        }

        // GitHub's branches for git in the container, written as a new file: never over one that is there.
        await WriteNewAsync(Path.Combine(inbox, order.Name + ".heads"), string.Concat(heads.Select(static head => head.Value + " " + head.Key + "\n")) + (remote.DefaultBranch is { } chosen ? "default " + chosen + "\n" : string.Empty), cancellationToken).ConfigureAwait(false);
        HashSet<string> haves = [.. order.Haves.Where(GitCommits.IsId).Take(MaxHaves)];
        string[] wants = [.. heads.Values.Distinct(StringComparer.Ordinal).Where(want => !haves.Contains(want)).Order(StringComparer.Ordinal)];
        wire.RequireAccount(account);
        if (wants.Length == 0)
        {
            return new GitHubFetched(heads, remote.DefaultBranch, null, 0);
        }

        byte[] request = FetchRequest(wants, haves, remote.Capabilities);
        string name = order.Name + ".pack";
        string path = Path.Combine(inbox, name);
        long bytes;
        await using (EgressResponse answer = await wire.ExchangeAsync(account, order.Repository, GitHubWire.UploadPack, request, cancellationToken).ConfigureAwait(false))
        {
            bytes = await GitPackReceiver.ReceiveAsync(answer.Body, path, remote.Capabilities.Contains("side-band-64k"), MaxFetchBytes, cancellationToken).ConfigureAwait(false);
        }
        wire.RequireAccount(account);
        return new GitHubFetched(heads, remote.DefaultBranch, name, bytes);
    }

    /// <summary>The push's request: the one command, the capabilities GitHub offered that it uses, a flush, the pack.</summary>
    internal static byte[] Request(string old, string commit, string branch, IReadOnlySet<string> offered, ReadOnlySpan<byte> pack)
    {
        string[] wanted = [.. PushCapabilities.Where(offered.Contains), Agent];
        var buffer = new ArrayBufferWriter<byte>();
        GitPackets.Write(buffer, old + " " + commit + " refs/heads/" + branch + "\0" + string.Join(' ', wanted) + "\n");
        GitPackets.WriteFlush(buffer);
        buffer.Write(pack.Length == 0 ? EmptyPack() : pack);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>A fetch's request: the wants, a flush, the haves, done; the capabilities on the first want, only those GitHub offered.</summary>
    internal static byte[] FetchRequest(IReadOnlyList<string> wants, IReadOnlyCollection<string> haves, IReadOnlySet<string> offered)
    {
        string[] wanted = [.. FetchCapabilities.Where(offered.Contains), Agent];
        var buffer = new ArrayBufferWriter<byte>();
        for (int index = 0; index < wants.Count; index++)
        {
            GitPackets.Write(buffer, "want " + wants[index] + (index == 0 ? " " + string.Join(' ', wanted) : string.Empty) + "\n");
        }

        GitPackets.WriteFlush(buffer);
        foreach (string have in haves)
        {
            GitPackets.Write(buffer, "have " + have + "\n");
        }

        GitPackets.Write(buffer, "done\n");
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>A pack of no objects: git's header, a count of 0, and the SHA-1 of the two.</summary>
    internal static byte[] EmptyPack()
    {
        byte[] head = new byte[12];
        "PACK"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(4), 2);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA1);
        hash.AppendData(head);
        return [.. head, .. hash.GetHashAndReset()];
    }

    private static async Task WriteNewAsync(string path, string text, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await file.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken).ConfigureAwait(false);
    }

    private static string Repos(string repository) => "/repos/" + string.Join('/', repository.Split('/').Select(Uri.EscapeDataString));

    private static string Short(string id) => id[..7];

    private static async Task<GitAdvertisement> ReadAdvertisementAsync(Stream body, string service, CancellationToken cancellationToken)
    {
        try
        {
            return await GitAdvertisement.ReadAsync(body, service, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException unreadable)
        {
            throw new Ag1Exception(ErrorCodes.GitHubGitFailed, unreadable.Message + " Nothing was sent.", unreadable);
        }
    }

    /// <summary>The commits whose bytes hash to their names; refuses the push when any does not.</summary>
    private static Dictionary<string, GitCommit> Verified(IReadOnlyList<(string Id, ReadOnlyMemory<byte> Raw)> commits)
    {
        var verified = new Dictionary<string, GitCommit>(StringComparer.Ordinal);
        foreach ((string id, ReadOnlyMemory<byte> raw) in commits.Take(GitCommits.MaxRead))
        {
            verified[id] = GitCommits.Read(id, raw.Span)
                ?? throw new Ag1Exception(ErrorCodes.GitHubPushRefused, $"The folder's git gave bytes for commit {Short(id)} that are not that commit; nothing was sent.");
        }

        return verified;
    }

    /// <summary>
    /// Whether the push only adds commits on top of <paramref name="old"/>: a walk through the commits read reaches it, or GitHub says
    /// <paramref name="old"/> is behind or at a commit where the walk left the commits read.
    /// </summary>
    private async Task<bool> AddsOnlyAsync(int account, GitHubPushOrder order, string old, IReadOnlyDictionary<string, GitCommit> commits, CancellationToken cancellationToken)
    {
        (bool proven, IReadOnlyList<string> edge) = GitCommits.Descends(order.Commit, old, commits);
        if (proven)
        {
            return true;
        }

        foreach (string reached in edge)
        {
            GitHubAnswer compared = await client.SendAsync("GET", Repos(order.Repository) + "/compare/" + old + "..." + reached + "?per_page=1", Domain.GitHub.GitHubRequest.Json, null, GitHubActionClass.Read, order.Repository, cancellationToken, account).ConfigureAwait(false);
            if (compared.Succeeded && ComparedStatus().Match(Encoding.UTF8.GetString(compared.Body)) is { Success: true } status && status.Groups["state"].Value is "ahead" or "identical")
            {
                return true;
            }
        }

        return false;
    }

    private async Task<(string? Reason, string Said)> SendPushAsync(int account, string repository, byte[] request, string branch, CancellationToken cancellationToken)
    {
        await using EgressResponse answer = await wire.ExchangeAsync(account, repository, GitHubWire.ReceivePack, request, cancellationToken).ConfigureAwait(false);
        try
        {
            var report = await GitPushReport.ReadAsync(answer.Body, branch, cancellationToken).ConfigureAwait(false);
            wire.RequireAccount(account);
            return report;
        }
        catch (InvalidDataException unreadable)
        {
            throw new Ag1Exception(ErrorCodes.GitHubGitFailed, unreadable.Message + " Whether the push arrived is not known: fetch to see what the branch holds on GitHub.", unreadable);
        }
    }

    [GeneratedRegex("\"status\"\\s*:\\s*\"(?<state>ahead|behind|identical|diverged)\"", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex ComparedStatus();
}
