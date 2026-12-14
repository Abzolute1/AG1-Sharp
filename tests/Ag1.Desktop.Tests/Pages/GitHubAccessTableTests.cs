using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.GitHub;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings → GitHub → What models may do, against a scripted GitHub (<see cref="GitHubSamples"/>): each change sends the whole table
/// (<c>github.access.set</c> replaces it) with the default, the caps, a repository's level, kinds of write and exceptions in their words;
/// what a repository's settings mean, in the Domain's sentences; owners' patterns checked before they are sent; the repositories a page
/// of 30 at a time; and a change made elsewhere read again without losing the pages shown.
/// </summary>
public sealed class GitHubAccessTableTests
{
    private const string Site = "octocat/site";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(GitHubConnectionViewModel Page, SampleSettingsCalls Host, GitHubSamples GitHub)> ConnectedAsync(GitHubAccessBody? table = null)
    {
        var host = new SampleSettingsCalls();
        var github = new GitHubSamples { Status = GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device), Table = table ?? new GitHubAccessBody("write", []) };
        github.Install(host);
        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => new ModelListBody([new ModelProfileBody("opus", ModelProtocols.Anthropic, "claude-opus-5-5", 200_000, 32_000, Local: false, "https://api.anthropic.com", NeedsKey: true, 60_000, 60_000)], Default: "opus"));
        var page = new GitHubConnectionViewModel(host, new InlineUi(), new GitHubClock(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero)));
        await page.LoadAsync(Ct);
        return (page, host, github);
    }

    private static GitHubAccessBody LastSent(SampleSettingsCalls host) =>
        (GitHubAccessBody)host.Sent.Last(static sent => string.Equals(sent.Method, GitHubMethods.AccessSet, StringComparison.Ordinal)).Body;

    [Fact]
    public async Task The_default_its_kinds_of_write_and_the_caps_are_sent_as_the_whole_table_in_their_words()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, GitHubSamples github) = await ConnectedAsync(new GitHubAccessBody("write", [new GitHubAccessRuleBody(Site, "*", "read")]));
        Assert.Equal("The most exact rule decides.", page.Access!.Explanation);

        Assert.True(await page.SetDefaultAsync("read", Ct));
        Assert.Equal(new GitHubAccessBody("read", github.Table.Rules), LastSent(host) with { Rules = github.Table.Rules });
        Assert.Null(LastSent(host).Explanation);
        Assert.Equal([new GitHubAccessRuleBody(Site, "*", "read")], LastSent(host).Rules);

        Assert.True(await page.SetCapAsync(local: true, "read", Ct));
        Assert.Equal(new GitHubCapsBody("read", "write"), LastSent(host).Caps);
        Assert.True(await page.SetCapAsync(local: false, "none", Ct));
        Assert.Equal(new GitHubCapsBody("read", "none"), LastSent(host).Caps);
        Assert.Equal((1, 2), (GitHubTable.CapIndex(page.Access!, local: true), GitHubTable.CapIndex(page.Access!, local: false)));
        Assert.Equal(["No limit", "Read only", "Blocked"], GitHubTable.CapWords);

        Assert.True(await page.SetCapAsync(local: true, "write", Ct));
        Assert.True(await page.SetCapAsync(local: false, "write", Ct));
        Assert.Null(LastSent(host).Caps);

        Assert.True(await page.SetDefaultClassAsync(GitHubActionClass.Merge, GitHubClassSetting.Allowed, Ct));
        IReadOnlyDictionary<string, string> words = LastSent(host).DefaultClasses!;
        Assert.Equal(["comment", "pullRequest", "push", "merge", "workflows", "pushDefault", "forcePush"], words.Keys, StringComparer.Ordinal);
        Assert.Equal(["allowed", "allowed", "allowed", "allowed", "ask", "off", "off"], words.Values, StringComparer.Ordinal);
        Assert.Equal(("read", "Saved. It applies to the next GitHub request of every chat."), (page.Access!.Default, page.Note));
        Assert.Equal(["Blocked", "Read only", "Read and write"], GitHubTable.LevelWords);
        Assert.Equal(["Allowed", "Ask first", "Off"], GitHubTable.SettingWords);
    }

    [Fact]
    public async Task A_repositorys_level_kinds_of_write_and_exceptions_are_rules_of_the_table()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _) = await ConnectedAsync();
        Assert.Equal(0, GitHubTable.RepositoryIndex(page.Access!, Site));

        // A kind of write on a repository without a rule: a rule at the level every model has there now, so nothing else changes.
        Assert.True(await page.SetClassAsync(Site, GitHubActionClass.PushDefault, GitHubClassSetting.Ask, Ct));
        GitHubAccessRuleBody rule = Assert.Single(LastSent(host).Rules);
        Assert.Equal((Site, "*", "write", "ask"), (rule.Repository, rule.Model, rule.Access, rule.Classes!["pushDefault"]));
        Assert.Equal(3, GitHubTable.RepositoryIndex(page.Access!, Site));

        // An exception for one model starts from what every model has there, then gets its own level.
        Assert.Contains(page.ChoicesFor(Site), static choice => string.Equals(choice.Rule, "opus", StringComparison.Ordinal) && !choice.Local);
        Assert.True(await page.SetRepositoryAsync(Site, "write", Ct, "opus"));
        Assert.Equal("ask", GitHubTable.RuleOf(page.Access!, Site, "opus")!.Classes!["pushDefault"]);
        Assert.True(await page.SetRepositoryAsync(Site, "read", Ct, "opus"));
        Assert.Equal(("read", "ask"), (GitHubTable.RuleOf(page.Access!, Site, "opus")!.Access, GitHubTable.RuleOf(page.Access!, Site, "opus")!.Classes!["pushDefault"]));
        Assert.DoesNotContain(page.ChoicesFor(Site), static choice => string.Equals(choice.Rule, "opus", StringComparison.Ordinal));
        Assert.Equal("opus", Assert.Single(GitHubTable.Exceptions(page.Access!, Site)).Model);
        Assert.Equal(page.ChoiceOf("opus").Name + " may read octocat/site, but not write to it.", GitHubTable.SummaryOf(page.Access!, Site, page.ChoiceOf("opus")));
        Assert.Equal(("qwen-typed", false), (page.ChoiceOf("qwen-typed").Name, page.ChoiceOf("qwen-typed").Known));

        // The repository back to the default keeps the exception; removing the exception leaves no rule.
        Assert.True(await page.SetRepositoryAsync(Site, null, Ct));
        Assert.Equal([new GitHubAccessRuleBody(Site, "opus", "read", GitHubTable.RuleOf(page.Access!, Site, "opus")!.Classes)], LastSent(host).Rules);
        Assert.True(await page.SetRepositoryAsync(Site, null, Ct, "opus"));
        Assert.Empty(LastSent(host).Rules);
    }

    [Fact]
    public async Task A_repository_with_a_rule_says_what_it_means_for_every_model_and_for_a_kind_a_cap_lowers()
    {
        (GitHubConnectionViewModel page, _, _) = await ConnectedAsync(new GitHubAccessBody("read", [new GitHubAccessRuleBody(Site, "*", "write")], Caps: new GitHubCapsBody("read", "write")));

        Assert.Equal(
            "Every model may read octocat/site, comment, open pull requests and push to its own branches. It asks first to merge or re-run workflows. It may not push to the default branch or force push. "
            + "Models on this PC may read octocat/site, but not write to it.",
            page.SummaryOf(Site));
        Assert.Equal(string.Empty, page.SummaryOf("octocat/notes"));
        Assert.True(GitHubTable.Writes(page.Access!, Site));
        Assert.False(GitHubTable.Writes(page.Access!, "octocat/notes"));

        Assert.True(await page.SetCapAsync(local: false, "none", Ct));
        Assert.EndsWith("Models on this PC may read octocat/site, but not write to it. Cloud models may not use octocat/site.", page.SummaryOf(Site), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_owners_pattern_is_checked_before_it_is_sent_and_said_as_every_repository_of_that_owner()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _) = await ConnectedAsync();

        Assert.False(await page.AddPatternAsync("acme", "read", Ct));
        Assert.Equal("'acme' is not an owner or a repository. Write an owner and a star, such as acme/*, or one repository, such as acme/site.", page.Note);
        Assert.False(await page.AddPatternAsync(" * ", "read", Ct));
        Assert.False(await page.AddPatternAsync("acme/we b", "read", Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, GitHubMethods.AccessSet, StringComparison.Ordinal));

        Assert.True(await page.AddPatternAsync(" acme/* ", "read", Ct));
        Assert.Equal([new GitHubAccessRuleBody("acme/*", "*", "read")], LastSent(host).Rules);
        Assert.Equal(["acme/*"], GitHubTable.Patterns(page.Access!));
        Assert.Equal("Every model may read every repository of acme, but not write to it.", page.SummaryOf("acme/*"));
    }

    [Fact]
    public async Task Refusals_of_the_table_are_said_plainly_and_change_nothing_shown()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _) = await ConnectedAsync();
        _ = host.Refuse(GitHubMethods.AccessSet, "Two rules name acme/site for qwen; keep one. Nothing was changed");

        Assert.False(await page.SetDefaultAsync("none", Ct));

        Assert.Equal(("write", "Two rules name acme/site for qwen; keep one. Nothing was changed."), (page.Access!.Default, page.Note));
    }

    [Fact]
    public async Task Repositories_come_30_at_a_time_searched_and_a_change_made_elsewhere_keeps_the_pages_shown()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, GitHubSamples github) = await ConnectedAsync();
        Assert.Equal((30, "Show 12 more", "Showing 30 of 42 repositories."), (page.Repositories.Count, page.MoreWords, page.ShownWords));

        await page.MoreAsync(Ct);
        Assert.Equal((42, string.Empty, "Showing 42 of 42 repositories."), (page.Repositories.Count, page.MoreWords, page.ShownWords));

        int lists = host.Sent.Count(static sent => string.Equals(sent.Method, GitHubMethods.ReposList, StringComparison.Ordinal));
        github.Table = new GitHubAccessBody("none", []);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(GitHubConnectionViewModel.Access), StringComparison.Ordinal))
            {
                changed.TrySetResult();
            }
        };
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, GitHubMethods.Changed, IpcBody.Encode(new GitHubChangedBody(GitHubChanges.Access))));
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(("none", 42), (page.Access!.Default, page.Repositories.Count));
        Assert.Equal(lists, host.Sent.Count(static sent => string.Equals(sent.Method, GitHubMethods.ReposList, StringComparison.Ordinal)));

        await page.SearchAsync("  repo-04 ", Ct);
        Assert.Equal(new GitHubReposListBody("repo-04", 1), host.Sent[^1].Body);
        Assert.Equal(["octocat/repo-040", "octocat/repo-041", "octocat/repo-042"], page.Repositories.Select(static repository => repository.FullName), StringComparer.Ordinal);
        Assert.Equal(string.Empty, page.MoreWords);
    }

    [Fact]
    public async Task Each_switch_is_sent_with_the_whole_table_and_the_others_keep_their_settings()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _) = await ConnectedAsync();
        Assert.Equal(new GitHubSwitchesBody(AskAfterOutside: true, CoAuthor: false, FullRightsSignIn: false), GitHubTable.SwitchesOf(page.Access!));

        Assert.True(await page.SetSwitchAsync("fullRightsSignIn", true, Ct));
        Assert.Equal(new GitHubSwitchesBody(AskAfterOutside: true, CoAuthor: false, FullRightsSignIn: true), LastSent(host).Switches);
        Assert.Equal("write", LastSent(host).Default);
        Assert.Throws<ArgumentOutOfRangeException>(() => GitHubTable.WithSwitch(page.Access!, "approve", true));
    }
}
