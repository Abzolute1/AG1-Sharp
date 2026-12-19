namespace Ag1.Contracts.Ipc;

// The GitHub connection and the owner's access table (the owner's request of 2026-12-03). No token ever crosses this boundary: the
// connection is made by GitHub's browser authorization, the Host keeps its own copy of the token in the vault, and answers say only
// who is connected and how.

/// <summary>The methods of the GitHub connection and its access table.</summary>
public static class GitHubMethods
{
    /// <summary>Whether GitHub is connected, as whom, by which way, with what GitHub reports of the token; and the ways to connect.</summary>
    public const string Status = "github.status";

    /// <summary>Owner only: begins connecting, by GitHub's own device sign-in or the GitHub CLI's; answers the one-time code and the page to open.</summary>
    public const string ConnectStart = "github.connect.start";

    /// <summary>Owner only: where a connection being made stands; connected once the owner approved it on GitHub.</summary>
    public const string ConnectPoll = "github.connect.poll";

    /// <summary>Owner only: stops a connection being made.</summary>
    public const string ConnectCancel = "github.connect.cancel";

    /// <summary>Owner only: removes AG1 Sharp's own copy of the token; the GitHub CLI and other apps stay signed in.</summary>
    public const string Disconnect = "github.disconnect";

    /// <summary>Owner only: the owner's repositories and organisations, searchable, a page at a time, read from GitHub and kept briefly.</summary>
    public const string ReposList = "github.repos.list";

    /// <summary>Owner only: the access table.</summary>
    public const string AccessRead = "github.access.read";

    /// <summary>Owner only: replaces the access table; it applies to the next GitHub request of every session.</summary>
    public const string AccessSet = "github.access.set";

    /// <summary>Owner only: the record of what models did on GitHub, newest first, for one repository or model or for all (2026-12-03).</summary>
    public const string ActivityList = "github.activity.list";

    /// <summary>Owner only: empties the record of what models did on GitHub; only the owner ever does.</summary>
    public const string ActivityClear = "github.activity.clear";

    /// <summary>Event: the connection, the access table or the record changed; the body is a <see cref="GitHubChangedBody"/>. Not durable.</summary>
    public const string Changed = "github.changed";

    /// <summary>Every method of this family.</summary>
    public static IReadOnlyList<string> All { get; } = [Status, ConnectStart, ConnectPoll, ConnectCancel, Disconnect, ReposList, AccessRead, AccessSet, ActivityList, ActivityClear];

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } = [ConnectStart, ConnectPoll, ConnectCancel, Disconnect, ReposList, AccessRead, AccessSet, ActivityList, ActivityClear];
}

/// <summary>The ways GitHub is connected, in the order they are offered.</summary>
public static class GitHubWays
{
    /// <summary>AG1 Sharp's own GitHub app, signed in with a one-time code on GitHub's page; offered when the build or <c>github.json</c> names the app.</summary>
    public const string Device = "device";

    /// <summary>The GitHub CLI's browser sign-in; AG1 Sharp keeps a copy of the CLI's token.</summary>
    public const string Cli = "cli";

    /// <summary>A token the owner pasted.</summary>
    public const string Token = "token";
}

/// <summary>What changed, in <see cref="GitHubChangedBody"/>.</summary>
public static class GitHubChanges
{
    /// <summary>GitHub was connected.</summary>
    public const string Connected = "connected";

    /// <summary>GitHub was disconnected.</summary>
    public const string Disconnected = "disconnected";

    /// <summary>A connection being made moved on: a code is shown, it failed, expired or was stopped.</summary>
    public const string Connecting = "connecting";

    /// <summary>The access table changed.</summary>
    public const string Access = "access";

    /// <summary>The record of what models did on GitHub was emptied.</summary>
    public const string Activity = "activity";
}

/// <summary><c>github.status</c>'s request.</summary>
/// <param name="Check">Whether to ask GitHub now who the token belongs to and what it may do; the last answer kept when null or false.</param>
public sealed record GitHubStatusRequestBody(bool? Check = null);

/// <summary><c>github.status</c>'s answer.</summary>
/// <param name="Connected">Whether AG1 Sharp holds a token.</param>
/// <param name="Summary">One line for a person, such as "Connected as octocat with the GitHub CLI".</param>
/// <param name="Login">The account's login; null when not connected or not known.</param>
/// <param name="Name">The account's display name; null when it has none.</param>
/// <param name="Way">How it was connected: one of <see cref="GitHubWays"/>; null when not connected.</param>
/// <param name="Scopes">The token's scopes as GitHub reports them; empty for a fine-grained token, whose permissions GitHub does not list.</param>
/// <param name="TokenKind">The kind of token in words, such as "OAuth token (GitHub CLI)" or "Fine-grained personal access token"; null when not connected.</param>
/// <param name="ExpiresAt">When the token expires, as GitHub reports it; null when it does not, or is not known.</param>
/// <param name="ConnectedAt">When it was connected, ISO 8601; null when not known.</param>
/// <param name="CheckedAt">When GitHub was last asked about the token, ISO 8601; null for never.</param>
/// <param name="Problem">What is wrong, in plain words, such as a token GitHub no longer accepts; null for nothing.</param>
/// <param name="Ways">Each way to connect, in the order offered, and whether it is available.</param>
/// <param name="WayWords">How it was connected in words: "AG1 Sharp's GitHub app", "the GitHub CLI" or "a token"; null when not connected.</param>
/// <param name="Permissions">What the connection lets AG1 Sharp do on GitHub, in one line of words; null when not connected.</param>
/// <param name="Renews">Whether AG1 Sharp renews the sign-in by itself until <paramref name="ExpiresAt"/> (AG1 Sharp's app, every eight hours).</param>
/// <param name="Installations">For AG1 Sharp's app: each account it is installed on and the repositories that installation covers; null otherwise.</param>
/// <param name="Links">Pages on GitHub that belong with this state, such as where to install the app or remove its access; null for none.</param>
/// <param name="Next">After a disconnect: what is left on GitHub and where to remove it, in one or two sentences; null otherwise.</param>
public sealed record GitHubStatusBody(bool Connected, string Summary, IReadOnlyList<string> Scopes, IReadOnlyList<GitHubWayBody> Ways, string? Login = null, string? Name = null, string? Way = null, string? TokenKind = null, string? ExpiresAt = null, string? ConnectedAt = null, string? CheckedAt = null, string? Problem = null, string? WayWords = null, string? Permissions = null, bool Renews = false, IReadOnlyList<GitHubInstallationBody>? Installations = null, IReadOnlyList<GitHubLinkBody>? Links = null, string? Next = null);

/// <summary>One account AG1 Sharp's GitHub app is installed on.</summary>
/// <param name="Id">The installation's id on GitHub.</param>
/// <param name="Account">The account's login: the owner's own, or an organisation's.</param>
/// <param name="Organization">Whether the account is an organisation.</param>
/// <param name="AllRepositories">Whether the installation covers every repository of the account, present and future.</param>
/// <param name="Words">One line, such as "Your account: 4 repositories" or "acme: all repositories".</param>
/// <param name="ChangePage">The page on GitHub where the selection is changed.</param>
/// <param name="Repositories">How many repositories it covers when it covers selected ones; null when not known or all (then left out of the message).</param>
public sealed record GitHubInstallationBody(long Id, string Account, bool Organization, bool AllRepositories, string Words, string ChangePage, int? Repositories = null);

/// <summary>A page on GitHub with what it is for.</summary>
/// <param name="Words">What the page is for, such as "Remove the app's access on GitHub".</param>
/// <param name="Page">The page, always <c>https://github.com/...</c>.</param>
public sealed record GitHubLinkBody(string Words, string Page);

/// <summary>One way to connect.</summary>
/// <param name="Id">One of <see cref="GitHubWays"/>.</param>
/// <param name="Label">Its name in words.</param>
/// <param name="Available">Whether it can be used on this PC now.</param>
/// <param name="Detail">What it does, or why it is not available and what to do about it, in one line.</param>
public sealed record GitHubWayBody(string Id, string Label, bool Available, string Detail);

/// <summary><c>github.connect.start</c>'s request.</summary>
/// <param name="Way"><c>device</c> or <c>cli</c>; the first available when null.</param>
public sealed record GitHubConnectStartBody(string? Way = null);

/// <summary>A connection being made: <c>github.connect.start</c>'s, <c>.poll</c>'s and <c>.cancel</c>'s answer.</summary>
/// <param name="FlowId">Its id, which poll and cancel name.</param>
/// <param name="Way">One of <see cref="GitHubWays"/>.</param>
/// <param name="State"><c>waiting</c> for the owner on GitHub, <c>connected</c>, <c>failed</c>, <c>expired</c> or <c>cancelled</c>.</param>
/// <param name="Message">What to do or what happened, in plain words.</param>
/// <param name="Code">The one-time code to enter on GitHub; null once it is not needed.</param>
/// <param name="Page">The page to open, where the code is entered; null once it is not needed.</param>
/// <param name="ExpiresAt">When the code stops working, ISO 8601; null when not known.</param>
/// <param name="IntervalSeconds">How often to poll, in seconds.</param>
/// <param name="Status">The connection's status once connected; null before.</param>
public sealed record GitHubConnectBody(string FlowId, string Way, string State, string Message, string? Code = null, string? Page = null, string? ExpiresAt = null, int IntervalSeconds = 5, GitHubStatusBody? Status = null);

/// <summary>Names a connection being made.</summary>
/// <param name="FlowId">Its id.</param>
public sealed record GitHubFlowBody(string FlowId);

/// <summary><c>github.repos.list</c>'s request.</summary>
/// <param name="Query">Words to look for in the repositories' names and descriptions; null for all.</param>
/// <param name="Page">The page, from 1; 1 when null.</param>
/// <param name="Refresh">Whether to read GitHub again rather than what was read in the last two minutes.</param>
public sealed record GitHubReposListBody(string? Query = null, int? Page = null, bool? Refresh = null);

/// <summary><c>github.repos.list</c>'s answer.</summary>
/// <param name="Repositories">This page, most recently pushed first.</param>
/// <param name="Owners">The owner's own login and the organisations the owner belongs to.</param>
/// <param name="Total">How many repositories match.</param>
/// <param name="Page">This page's number.</param>
/// <param name="Pages">How many pages there are.</param>
/// <param name="FetchedAt">When GitHub was read, ISO 8601.</param>
/// <param name="Note">What a person should know, such as that only the first 1,000 repositories are listed; null for nothing.</param>
public sealed record GitHubReposBody(IReadOnlyList<GitHubRepoBody> Repositories, IReadOnlyList<string> Owners, int Total, int Page, int Pages, string FetchedAt, string? Note = null);

/// <summary>One repository.</summary>
/// <param name="FullName"><c>owner/name</c>.</param>
/// <param name="Private">Whether it is private.</param>
/// <param name="Description">Its description, plain text, at most 200 characters; null for none.</param>
/// <param name="Access">What the table gives every model on it: <c>none</c>, <c>read</c> or <c>write</c>.</param>
/// <param name="Rule">Whether a rule names this repository outright.</param>
/// <param name="YourPermission">What GitHub lets the owner do there: <c>admin</c>, <c>write</c> or <c>read</c>.</param>
public sealed record GitHubRepoBody(string FullName, bool Private, string Access, bool Rule, string YourPermission, string? Description = null);

/// <summary>The access table: <c>github.access.read</c>'s answer and <c>github.access.set</c>'s request and answer (2026-12-03).</summary>
/// <param name="Default"><c>none</c>, <c>read</c> or <c>write</c>: every repository, every model, unless a rule says otherwise.</param>
/// <param name="Rules">The rules. The one that names a request most exactly decides it; of two equally exact, the stricter.</param>
/// <param name="Explanation">How the table is read, in plain words; ignored in a request.</param>
/// <param name="DefaultClasses">
/// The default's setting of each class of writes, by class word (<c>comment</c>, <c>pullRequest</c>, <c>push</c>, <c>merge</c>,
/// <c>workflows</c>, <c>pushDefault</c>, <c>forcePush</c>) to <c>allowed</c>, <c>ask</c> or <c>off</c>; a class not named keeps its
/// default. Null for the defaults.
/// </param>
/// <param name="Caps">The most the models on this PC, and the cloud models, may do in any repository; null for no cap.</param>
/// <param name="Switches">The owner's three switches beside the table (GitHub stage 2); null in a request keeps them as they are.</param>
/// <param name="Revision">The version read before editing. A stale whole-table write is refused.</param>
public sealed record GitHubAccessBody(string Default, IReadOnlyList<GitHubAccessRuleBody> Rules, string? Explanation = null, IReadOnlyDictionary<string, string>? DefaultClasses = null, GitHubCapsBody? Caps = null, GitHubSwitchesBody? Switches = null, string? Revision = null);

/// <summary>One rule of the access table.</summary>
/// <param name="Repository"><c>*</c>, <c>owner/*</c> or <c>owner/name</c>.</param>
/// <param name="Model"><c>*</c>, <c>local</c>, <c>cloud</c>, or one model's profile id or name.</param>
/// <param name="Access"><c>none</c>, <c>read</c> or <c>write</c>.</param>
/// <param name="Classes">Under <c>write</c>, the setting of each class of writes as in <see cref="GitHubAccessBody.DefaultClasses"/>; null for the defaults.</param>
public sealed record GitHubAccessRuleBody(string Repository, string Model, string Access, IReadOnlyDictionary<string, string>? Classes = null);

/// <summary>The caps: never more than this, in any repository, whatever a rule says (2026-12-03).</summary>
/// <param name="Local">For the models on this PC: <c>none</c>, <c>read</c> or <c>write</c> (no cap).</param>
/// <param name="Cloud">For cloud models: <c>none</c>, <c>read</c> or <c>write</c> (no cap).</param>
public sealed record GitHubCapsBody(string Local, string Cloud);

/// <summary>The owner's three GitHub switches (GitHub stage 2).</summary>
/// <param name="AskAfterOutside">Ask before a model writes to another repository after it has read outside content; on by default.</param>
/// <param name="CoAuthor">Add the model as co-author on commits it makes; off by default.</param>
/// <param name="FullRightsSignIn">Commands run with my full rights may use my own git and GitHub CLI sign-in; off by default.</param>
public sealed record GitHubSwitchesBody(bool AskAfterOutside, bool CoAuthor, bool FullRightsSignIn);

/// <summary><c>github.activity.list</c>'s request.</summary>
/// <param name="Repository">Only this repository's entries, <c>owner/name</c>; null for every repository.</param>
/// <param name="Model">Only this model's entries, by its name; null for every model.</param>
/// <param name="Limit">The most entries answered, 1 to 500; 50 when null.</param>
public sealed record GitHubActivityListBody(string? Repository = null, string? Model = null, int? Limit = null);

/// <summary><c>github.activity.list</c>'s answer.</summary>
/// <param name="Entries">The entries, newest first.</param>
/// <param name="Total">How many entries match.</param>
/// <param name="Kept">The most entries the record keeps; older ones are dropped.</param>
public sealed record GitHubActivityBody(IReadOnlyList<GitHubActivityEntryBody> Entries, int Total, int Kept);

/// <summary>One GitHub request a model caused.</summary>
/// <param name="At">When, ISO 8601.</param>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="What">What it did in a few words, such as "Commented on issue #12".</param>
/// <param name="Result">How it ended in a few words, such as "Done" or "GitHub refused it: Not Found".</param>
/// <param name="Write">Whether it wrote.</param>
/// <param name="Model">The model's name; null when not known.</param>
/// <param name="SessionId">The chat it came from; null when not known.</param>
/// <param name="Status">GitHub's HTTP status; null when nothing was sent.</param>
/// <param name="Link">The page on GitHub it made or read, <c>https://github.com/...</c>; null for none.</param>
public sealed record GitHubActivityEntryBody(string At, string Repository, string What, string Result, bool Write, string? Model = null, string? SessionId = null, int? Status = null, string? Link = null);

/// <summary>Event <c>github.changed</c>.</summary>
/// <param name="Change">One of <see cref="GitHubChanges"/>.</param>
public sealed record GitHubChangedBody(string Change);
