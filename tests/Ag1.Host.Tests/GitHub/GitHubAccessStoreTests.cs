using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Mcp.Catalog.Support;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// The access table's file (2026-12-03): version 2 with the default settings of each kind of write, the two caps and each rule's own
/// settings; a version 1 file moved to version 2 without losing a rule, its copy kept; every change recorded; a bad table refused; a
/// file that cannot be read, or of a later version, fails closed and says so.
/// </summary>
public sealed class GitHubAccessStoreTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string File(string name) => Path.Combine(_folder.Path, name);

    [Fact]
    public void A_stale_editor_cannot_restore_permissions_that_another_editor_removed()
    {
        var store = new GitHubAccessStore(_folder.Path, TimeProvider.System);
        GitHubAccessBody first = store.Body();
        GitHubAccessBody second = store.Body();
        GitHubAccessBody saved = store.Set(first with { Default = "none" }, requireRevision: true);
        Assert.NotEqual(first.Revision, saved.Revision, StringComparer.Ordinal);
        Assert.Throws<Ag1Exception>(() => store.Set(second with { Caps = new GitHubCapsBody("read", "read") }, requireRevision: true));
        Assert.Throws<Ag1Exception>(() => store.Set(second with { Revision = null }, requireRevision: true));
        Assert.Equal("none", new GitHubAccessStore(_folder.Path, TimeProvider.System).Body().Default);
    }

    [Fact]
    public void A_new_table_is_read_and_write_for_every_model_with_the_default_settings_and_no_caps()
    {
        var store = new GitHubAccessStore(_folder.Path, TimeProvider.System);

        GitHubAccessBody body = store.Body();

        Assert.Equal(("write", 0, "write", "write"), (body.Default, body.Rules.Count, body.Caps!.Local, body.Caps.Cloud));
        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["comment"] = "allowed", ["pullRequest"] = "allowed", ["push"] = "allowed", ["merge"] = "ask", ["workflows"] = "ask", ["pushDefault"] = "off", ["forcePush"] = "off" },
            body.DefaultClasses);
        Assert.False(System.IO.File.Exists(File("github-access.json")));
        Assert.DoesNotContain("still asks you every time", body.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void The_table_is_kept_as_version_2_its_changes_recorded_and_a_bad_one_refused()
    {
        var store = new GitHubAccessStore(_folder.Path, TimeProvider.System);

        store.Set(new("read", [new("octo/*", "cloud", "none"), new("octo/site", "*", "write", new Dictionary<string, string>(StringComparer.Ordinal) { ["merge"] = "allowed" })], Caps: new GitHubCapsBody("read", "write")));
        store.Set(store.Body() with { DefaultClasses = new Dictionary<string, string>(StringComparer.Ordinal) { ["comment"] = "ask" } });
        Ag1Exception bad = Assert.Throws<Ag1Exception>(() => store.Set(new("read", [new("not a repo", "*", "read")])));
        var reopened = new GitHubAccessStore(_folder.Path, TimeProvider.System);
        string[] history = System.IO.File.ReadAllLines(File("github-access-history.jsonl"));
        using JsonDocument file = JsonDocument.Parse(System.IO.File.ReadAllText(File("github-access.json")));

        Assert.Equal(ErrorCodes.GitHubAccessInvalid, bad.Code);
        Assert.Contains("Nothing was changed", bad.Message, StringComparison.Ordinal);
        Assert.Equal(GitHubAccessStore.Encode(store.Policy, indented: false), GitHubAccessStore.Encode(reopened.Policy, indented: false));
        Assert.Equal(GitHubAccess.Read, reopened.Policy.CapsOrNone.Local);
        Assert.Equal(GitHubClassSetting.Ask, reopened.Policy.DefaultClasses!.Comment);
        Assert.Equal(GitHubClassSetting.Allowed, reopened.Policy.Rules[1].Classes!.Merge);
        Assert.Equal(2, history.Length);
        Assert.Equal(2, file.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(["version", "default", "defaultClasses", "caps", "switches", "rules"], file.RootElement.EnumerateObject().Select(static member => member.Name), StringComparer.Ordinal);
        Assert.Equal("read", file.RootElement.GetProperty("caps").GetProperty("local").GetString());
        Assert.Equal("allowed", file.RootElement.GetProperty("rules")[1].GetProperty("classes").GetProperty("merge").GetString());
    }

    [Fact]
    public void A_set_without_caps_or_default_settings_keeps_the_ones_the_table_has()
    {
        var store = new GitHubAccessStore(_folder.Path, TimeProvider.System);
        store.Set(new("write", [], null, new Dictionary<string, string>(StringComparer.Ordinal) { ["push"] = "off" }, new GitHubCapsBody("none", "read")));

        store.Set(new("read", [new("octo/site", "*", "write")]));

        Assert.Equal((GitHubAccess.None, GitHubAccess.Read), (store.Policy.CapsOrNone.Local, store.Policy.CapsOrNone.Cloud));
        Assert.Equal(GitHubClassSetting.Off, store.Policy.DefaultClasses!.Push);
    }

    [Fact]
    public void A_version_1_table_moves_to_version_2_without_losing_a_rule_and_its_copy_is_kept()
    {
        const string Version1 = """
            {
              "default": "read",
              "rules": [
                { "repository": "*", "model": "local", "access": "none" },
                { "repository": "*", "model": "cloud", "access": "write" },
                { "repository": "acme/*", "model": "*", "access": "write" },
                { "repository": "acme/site", "model": "claude-opus-5-5", "access": "none" }
              ]
            }
            """;
        System.IO.File.WriteAllText(File("github-access.json"), Version1);

        var store = new GitHubAccessStore(_folder.Path, TimeProvider.System);

        GitHubAccessPolicy policy = store.Policy;
        Assert.Equal(GitHubAccess.Read, policy.Default);
        Assert.Equal((GitHubAccess.None, GitHubAccess.Write), (policy.CapsOrNone.Local, policy.CapsOrNone.Cloud));
        Assert.Equal(
            [("*", "cloud", GitHubAccess.Write), ("acme/*", "*", GitHubAccess.Write), ("acme/site", "claude-opus-5-5", GitHubAccess.None)],
            policy.Rules.Select(static rule => (rule.Repository, rule.Model, rule.Access)));
        Assert.Equal(GitHubClasses.Defaults, policy.DefaultClasses);
        Assert.Equal(Version1, System.IO.File.ReadAllText(File("github-access.v1.json")));
        using JsonDocument written = JsonDocument.Parse(System.IO.File.ReadAllText(File("github-access.json")));
        Assert.Equal(2, written.RootElement.GetProperty("version").GetInt32());
        Assert.Single(System.IO.File.ReadAllLines(File("github-access-history.jsonl")));

        // What each model may do is what it was, except that a cap is no longer raised by a more exact rule (the fix of 2026-12-03).
        var local = new GitHubModel("local", "qwen", Local: true);
        var cloud = new GitHubModel("anthropic", "claude-sonnet", Local: false);
        var opus = new GitHubModel("anthropic", "claude-opus-5-5", Local: false);
        Assert.Equal(GitHubAccess.None, policy.Resolve("acme/site", local));
        Assert.Equal(GitHubAccess.None, policy.Resolve("other/x", local));
        Assert.Equal(GitHubAccess.Write, policy.Resolve("other/x", cloud));
        Assert.Equal(GitHubAccess.Write, policy.Resolve("acme/tools", cloud));
        Assert.Equal(GitHubAccess.None, policy.Resolve("acme/site", opus));
        Assert.Equal(GitHubAccess.None, policy.Resolve("other/x", model: null));
        Assert.Equal(GitHubAccess.Read, (policy with { Caps = null }).Resolve("other/x", model: null));

        var again = new GitHubAccessStore(_folder.Path, TimeProvider.System);
        Assert.Equal(GitHubAccessStore.Encode(policy, indented: false), GitHubAccessStore.Encode(again.Policy, indented: false));
        Assert.Single(System.IO.File.ReadAllLines(File("github-access-history.jsonl")));
    }

    [Fact]
    public void Migrating_keeps_a_rule_for_every_repository_and_one_kind_of_model_that_gave_more_than_the_default_and_caps_one_that_gave_less()
    {
        var version1 = new GitHubAccessPolicy(GitHubAccess.Read, [new GitHubAccessRule("*", "local", GitHubAccess.Write), new GitHubAccessRule("*", "cloud", GitHubAccess.None)]);

        GitHubAccessPolicy migrated = GitHubAccessStore.Migrated(version1);

        Assert.Equal((GitHubAccess.Write, GitHubAccess.None), (migrated.CapsOrNone.Local, migrated.CapsOrNone.Cloud));
        Assert.Equal([("*", "local", GitHubAccess.Write)], migrated.Rules.Select(static rule => (rule.Repository, rule.Model, rule.Access)));
        Assert.Equal(GitHubAccess.Write, migrated.Resolve("any/repo", new GitHubModel("local", "qwen", Local: true)));
        Assert.Equal(GitHubAccess.None, migrated.Resolve("any/repo", new GitHubModel("anthropic", "opus", Local: false)));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"version\":3,\"default\":\"write\",\"rules\":[]}")]
    [InlineData("{\"version\":2,\"default\":\"write\",\"rules\":[],\"caps\":{\"local\":\"all\",\"cloud\":\"write\"}}")]
    [InlineData("{\"version\":2,\"default\":\"write\",\"rules\":[],\"defaultClasses\":{\"delete\":\"allowed\"}}")]
    [InlineData("{\"default\":\"everything\",\"rules\":[]}")]
    public void A_file_that_cannot_be_read_fails_closed_and_says_so(string text)
    {
        System.IO.File.WriteAllText(File("github-access.json"), text);

        var store = new GitHubAccessStore(_folder.Path, TimeProvider.System);

        Assert.Equal(GitHubAccess.None, store.Policy.Resolve("octo/hello", null));
        Assert.Equal(GitHubAccess.None, store.Policy.Resolve("octo/hello", new GitHubModel("local", "qwen", Local: true)));
        Assert.StartsWith("The GitHub access table could not be read", store.Body().Explanation, StringComparison.Ordinal);
        Assert.Equal(text, System.IO.File.ReadAllText(File("github-access.json")));
        Assert.False(System.IO.File.Exists(File("github-access.v1.json")));
    }
}
