using System.Text;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// Why GitHub refused a push, in plain words with the next step (research 4.10): a protected branch, a ruleset, a workflow file the app
/// may not change, a file over 100 MB, a private email address, a branch that moved, and anything else with GitHub's own words.
/// </summary>
internal static class GitPushWords
{
    /// <summary>The most characters of GitHub's messages kept.</summary>
    public const int MaxSaid = 600;

    /// <summary>The sentence for a push GitHub refused with <paramref name="reason"/> (its report) and <paramref name="said"/> (its messages).</summary>
    public static string Refused(string repository, string branch, string reason, string said)
    {
        string all = reason + "\n" + said;
        string quoted = Quote(said.Length > 0 ? said : reason);
        if (Has(all, "GH006") || Has(all, "protected branch"))
        {
            return $"{branch} is a protected branch of {repository}, and GitHub refused the push{quoted} Push to another branch and open a pull request instead.";
        }

        if (Has(all, "GH013") || Has(all, "rule violation"))
        {
            return $"A ruleset of {repository} refused the push to {branch}{quoted} Push to another branch and open a pull request, or ask the repository's owner.";
        }

        if (Has(all, "workflow"))
        {
            return $"GitHub refuses changes to workflow files (.github/workflows) from AG1 Sharp, which was not given that permission{quoted} Take the workflow change out of these commits, or push them yourself.";
        }

        if (Has(all, "GH001") || Has(all, "file size limit") || Has(all, "Large files detected"))
        {
            return $"A file in these commits is larger than GitHub's limit of 100 MB{quoted} Take it out of the commits, or track it with Git LFS, then push again.";
        }

        if (Has(all, "GH007") || Has(all, "private email"))
        {
            return "GitHub refuses commits that would show your private email address. Set the commits' author to your GitHub no-reply address "
                + "(AG1 Sharp uses it for commits made here when the folder sets no address of its own), for example with git commit --amend --reset-author, then push again.";
        }

        if (Has(all, "non-fast-forward") || Has(all, "fetch first") || Has(all, "stale info") || Has(all, "failed to update ref") || Has(all, "failed to lock"))
        {
            return $"{branch} on GitHub changed while pushing, so nothing was changed. Fetch or pull, then push again.";
        }

        return $"GitHub refused the push to {branch}{quoted} Nothing on GitHub was changed.";
    }

    /// <summary>GitHub's messages as one quoted passage, without control characters, ending the sentence before it.</summary>
    private static string Quote(string said)
    {
        var text = new StringBuilder();
        foreach (string line in said.Split('\n'))
        {
            string clean = new([.. line.Where(static c => !char.IsControl(c))]);
            clean = clean.Trim();
            if (clean.Length > 0)
            {
                text.Append(text.Length == 0 ? string.Empty : " ").Append(clean);
            }
        }

        string all = text.Length > MaxSaid ? text.ToString(0, MaxSaid - 1) + "…" : text.ToString();
        return all.Length == 0 ? "." : $". GitHub said: \"{all}\".";
    }

    private static bool Has(string text, string what) => text.Contains(what, StringComparison.OrdinalIgnoreCase);
}
