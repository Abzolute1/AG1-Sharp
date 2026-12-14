using Ag1.Security.Windows.Launching;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// The global git configuration the Host writes for a container (audit 2026-12-02, "git works"): the user's name and email,
/// sanitised, and nothing else of theirs; the workspace as a safe directory; no credential helper, include, hook path, alias,
/// pager or fsmonitor; and no transport.
/// </summary>
public sealed class ContainedGitConfigTests
{
    [Fact]
    public void Only_the_identity_and_two_harmless_settings_are_read_from_the_users_configuration()
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        ContainedGitConfig.Read(
            [
                "[user]", "\tname = \"Ada \\\"Lovelace\\\"\"", "\temail = ada@example.invalid ; a comment",
                "[core]", "\tautocrlf = true", "\tfsmonitor = C:/evil.exe", "\thooksPath = C:/hooks", "\tpager = evil",
                "[credential]", "\thelper = manager", "[include]", "\tpath = C:/other.gitconfig",
                "[includeIf \"gitdir:C:/\"]", "\tpath = C:/more.gitconfig", "[alias]", "\tst = !evil", "[init]", "\tdefaultBranch = main",
                "[url \"https://evil/\"]", "\tinsteadOf = https://github.com/",
            ],
            settings);

        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["user.name"] = "Ada \"Lovelace\"", ["user.email"] = "ada@example.invalid", ["core.autocrlf"] = "true", ["init.defaultbranch"] = "main" },
            settings);
    }

    [Fact]
    public void The_written_configuration_quotes_the_identity_and_adds_only_the_hosts_own_settings()
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["user.name"] = "Ada\n[core]\n\tfsmonitor = evil",
            ["user.email"] = "ada@example.invalid",
            ["core.autocrlf"] = "sometimes",
            ["init.defaultbranch"] = "main; rm -rf",
        };

        string text = ContainedGitConfig.Text(settings, @"C:\work\repo");

        // A control character in the user's value cannot start a line of its own: it is dropped, and the value stays one quoted string.
        Assert.Contains("\tname = \"Ada[core]fsmonitor = evil\"\n", text, StringComparison.Ordinal);
        Assert.Contains("\temail = \"ada@example.invalid\"\n", text, StringComparison.Ordinal);
        Assert.Contains("[safe]\n\tdirectory = \"C:/work/repo\"\n", text, StringComparison.Ordinal);
        Assert.Contains("\tfsmonitor = \"false\"\n", text, StringComparison.Ordinal);
        Assert.Contains("[credential]\n\thelper = \"\"\n", text, StringComparison.Ordinal);
        Assert.Contains("[protocol]\n\tallow = \"never\"\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("autocrlf", text, StringComparison.Ordinal);
        Assert.DoesNotContain("defaultBranch", text, StringComparison.Ordinal);
        Assert.DoesNotContain("include", text, StringComparison.Ordinal);
        Assert.DoesNotContain("alias", text, StringComparison.Ordinal);
        Assert.Equal(1, text.Split('\n').Count(static line => line.StartsWith("[core]", StringComparison.Ordinal)));
    }

    [Fact]
    public void Commits_carry_the_github_accounts_name_and_no_reply_address_only_where_the_user_names_none()
    {
        var identity = new GitIdentity("Mona\nLisa", "583231+octocat@users.noreply.github.com");
        var own = new Dictionary<string, string>(StringComparer.Ordinal) { ["user.name"] = "Ada", ["user.email"] = "ada@example.invalid" };
        var half = new Dictionary<string, string>(StringComparer.Ordinal) { ["user.name"] = "Ada" };

        string none = ContainedGitConfig.Text(new Dictionary<string, string>(StringComparer.Ordinal), @"C:\work\repo", identity);
        string users = ContainedGitConfig.Text(own, @"C:\work\repo", identity);
        string mixed = ContainedGitConfig.Text(half, @"C:\work\repo", identity);

        Assert.Contains("[user]\n\tname = \"MonaLisa\"\n\temail = \"583231+octocat@users.noreply.github.com\"\n", none, StringComparison.Ordinal);
        Assert.Contains("[user]\n\tname = \"Ada\"\n\temail = \"ada@example.invalid\"\n", users, StringComparison.Ordinal);
        Assert.DoesNotContain("noreply", users, StringComparison.Ordinal);
        Assert.Contains("[user]\n\tname = \"Ada\"\n\temail = \"583231+octocat@users.noreply.github.com\"\n", mixed, StringComparison.Ordinal);
    }
}
