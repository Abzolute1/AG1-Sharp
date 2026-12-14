using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The access table as messages carry it (<see cref="GitHubAccessBody"/>) and as the decision reads it (<see cref="GitHubAccessPolicy"/>),
/// both ways (2026-12-03): the Host keeps and enforces it, the CLI and the desktop show what it means.
/// </summary>
public static class GitHubAccessBodies
{
    /// <summary>The access word of <paramref name="access"/>: <c>none</c>, <c>read</c> or <c>write</c>.</summary>
    public static string Word(GitHubAccess access) => access switch
    {
        GitHubAccess.None => "none",
        GitHubAccess.Read => "read",
        _ => "write",
    };

    /// <summary>The access a word names.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-GH-007</c>: it names none.</exception>
    public static GitHubAccess Access(string? word) => word switch
    {
        "none" => GitHubAccess.None,
        "read" => GitHubAccess.Read,
        "write" => GitHubAccess.Write,
        _ => throw Invalid($"'{word}' is not an access: write none, read or write."),
    };

    /// <summary>The table a body describes.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-GH-007</c>: a word names nothing; nothing was changed.</exception>
    public static GitHubAccessPolicy PolicyOf(GitHubAccessBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return new GitHubAccessPolicy(
            Access(body.Default),
            [.. (body.Rules ?? []).Select(static rule => new GitHubAccessRule(rule.Repository?.Trim() ?? string.Empty, rule.Model?.Trim() ?? string.Empty, Access(rule.Access), ClassesOf(rule.Classes)))],
            ClassesOf(body.DefaultClasses),
            body.Caps is { } caps ? new GitHubModelCaps(Access(caps.Local), Access(caps.Cloud)) : null,
            body.Switches is { } switches ? new GitHubSwitches(switches.AskAfterOutside, switches.CoAuthor, switches.FullRightsSignIn) : null);
    }

    /// <summary>The body of a table, with <paramref name="explanation"/>.</summary>
    public static GitHubAccessBody BodyOf(GitHubAccessPolicy policy, string? explanation = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return new GitHubAccessBody(
            Word(policy.Default),
            [.. policy.Rules.Select(static rule => new GitHubAccessRuleBody(rule.Repository, rule.Model, Word(rule.Access), WordsOf(rule.Classes)))],
            explanation,
            WordsOf(policy.DefaultClasses),
            policy.Caps is { } caps ? new GitHubCapsBody(Word(caps.Local), Word(caps.Cloud)) : null,
            new GitHubSwitchesBody(policy.SwitchesOrDefault.AskAfterOutside, policy.SwitchesOrDefault.CoAuthor, policy.SwitchesOrDefault.FullRightsSignIn));
    }

    /// <summary>The settings words name, each class not named keeping its default; null for none named.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-GH-007</c>: a word names no class or no setting.</exception>
    public static GitHubClasses? ClassesOf(IReadOnlyDictionary<string, string>? words)
    {
        if (words is null)
        {
            return null;
        }

        GitHubClasses classes = GitHubClasses.Defaults;
        foreach ((string key, string value) in words)
        {
            GitHubActionClass actionClass = GitHubClasses.ClassOf(key) is { } named && named != GitHubActionClass.Read
                ? named
                : throw Invalid($"'{key}' is not a kind of GitHub write: write {string.Join(", ", GitHubClasses.Writes.Select(GitHubClasses.Key))}.");
            classes = classes.With(actionClass, GitHubClasses.SettingOf(value) ?? throw Invalid($"'{value}' is not a setting: write allowed, ask or off."));
        }

        return classes;
    }

    /// <summary>The words of every class's setting; null for null.</summary>
    public static IReadOnlyDictionary<string, string>? WordsOf(GitHubClasses? classes) =>
        classes is null ? null : GitHubClasses.Writes.ToDictionary(GitHubClasses.Key, actionClass => GitHubClasses.Word(classes.Of(actionClass)), StringComparer.Ordinal);

    private static Ag1Exception Invalid(string why) => new(ErrorCodes.GitHubAccessInvalid, why + " Nothing was changed.");
}
