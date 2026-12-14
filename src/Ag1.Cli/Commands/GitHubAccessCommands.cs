using System.CommandLine;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s github access</c>, <c>access default</c>, <c>access set</c>, <c>access remove</c> and <c>access cap</c> (2026-12-03): the table
/// of how far models may reach the owner's repositories, each kind of write's setting under read and write, and the caps for the models on
/// this PC and for cloud models; read, and changed one rule at a time. A change reads the table, changes one thing and sends the whole
/// table back, so what it does not name stays as it was.
/// </summary>
internal static class GitHubAccessCommands
{
    private const string ClassHelp = "A kind of write and its setting, as kind=setting: kinds comment, pullRequest, push, merge, workflows, pushDefault, forcePush; settings allowed, ask, off. May be given again.";

    public static Command Create(CliContext context)
    {
        var command = new Command("access", "Show how far models may reach your repositories, and change it.");
        command.SetAction((_, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            Write(context, await link.CallAsync<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, new EmptyBody(), token).ConfigureAwait(false));
            return ExitCodes.Success;
        }, token));
        command.Subcommands.Add(Default(context));
        command.Subcommands.Add(Set(context));
        command.Subcommands.Add(Remove(context));
        command.Subcommands.Add(Cap(context));
        return command;
    }

    private static Command Default(CliContext context)
    {
        var level = new Argument<string?>("access") { Description = "none, read or write; kept as it is when left out.", Arity = ArgumentArity.ZeroOrOne };
        var classes = ClassOption();
        var command = new Command("default", "Set how far every model may reach every repository unless a rule says otherwise, and each kind of write's setting.");
        command.Arguments.Add(level);
        command.Options.Add(classes);
        command.SetAction((parsed, token) =>
        {
            string? access = parsed.GetValue(level);
            if (Classes(context, parsed.GetValue(classes)) is not { } changes)
            {
                return Task.FromResult(ExitCodes.Usage);
            }

            if (access is null && changes.Count == 0)
            {
                context.Terminal.WriteError("ag1s: give the access (none, read or write), --class kind=setting, or both.");
                return Task.FromResult(ExitCodes.Usage);
            }

            return ChangeAsync(context, table => table with { Default = access ?? table.Default, DefaultClasses = Merge(table.DefaultClasses, changes) }, token);
        });
        return command;
    }

    private static Command Set(CliContext context)
    {
        var repository = new Argument<string>("repository") { Description = "owner/name, owner/* for all of one owner's, or * for all." };
        var level = new Argument<string>("access") { Description = "none, read or write." };
        var model = new Option<string?>("--model") { Description = "A model's name, local, or cloud; every model when left out." };
        var classes = ClassOption();
        var command = new Command("set", "Set how far models may reach a repository, or all of one owner's, and each kind of write's setting there.");
        command.Arguments.Add(repository);
        command.Arguments.Add(level);
        command.Options.Add(model);
        command.Options.Add(classes);
        command.SetAction((parsed, token) =>
        {
            string named = parsed.GetValue(repository)!;
            string who = parsed.GetValue(model) ?? "*";
            if (Classes(context, parsed.GetValue(classes)) is not { } changes)
            {
                return Task.FromResult(ExitCodes.Usage);
            }

            return ChangeAsync(context, table =>
            {
                // A rule set again keeps its place and the settings it is not told to change.
                GitHubAccessRuleBody? old = table.Rules.FirstOrDefault(rule => Same(rule, named, who));
                var rule = new GitHubAccessRuleBody(named, who, parsed.GetValue(level)!, Merge(old?.Classes, changes));
                return table with { Rules = old is null ? [.. table.Rules, rule] : [.. table.Rules.Select(one => ReferenceEquals(one, old) ? rule : one)] };
            }, token);
        });
        return command;
    }

    private static Command Remove(CliContext context)
    {
        var repository = new Argument<string>("repository") { Description = "The rule's repositories, as it names them." };
        var model = new Option<string?>("--model") { Description = "The rule's model; every model when left out." };
        var command = new Command("remove", "Remove a rule, so that the default or a broader rule applies again.");
        command.Arguments.Add(repository);
        command.Options.Add(model);
        command.SetAction((parsed, token) =>
        {
            string named = parsed.GetValue(repository)!;
            string who = parsed.GetValue(model) ?? "*";
            return ChangeAsync(context, table => table with { Rules = [.. table.Rules.Where(rule => !Same(rule, named, who))] }, token);
        });
        return command;
    }

    private static Command Cap(CliContext context)
    {
        var kind = new Argument<string>("models") { Description = "local for the models on this PC, cloud for the models a provider runs." };
        var level = new Argument<string>("access") { Description = "none, read, or write for no cap." };
        var command = new Command("cap", "Set the most the models on this PC, or cloud models, may do in any repository, whatever a rule says.");
        command.Arguments.Add(kind);
        command.Arguments.Add(level);
        command.SetAction((parsed, token) =>
        {
            string models = parsed.GetValue(kind)!.ToLowerInvariant();
            string access = parsed.GetValue(level)!.ToLowerInvariant();
            if (models is not ("local" or "cloud"))
            {
                context.Terminal.WriteError($"ag1s: '{Sanitizer.Clean(parsed.GetValue(kind)!)}' is not a kind of model: write local or cloud.");
                return Task.FromResult(ExitCodes.Usage);
            }

            if (access is not ("none" or "read" or "write"))
            {
                context.Terminal.WriteError($"ag1s: '{Sanitizer.Clean(parsed.GetValue(level)!)}' is not an access: write none, read, or write for no cap.");
                return Task.FromResult(ExitCodes.Usage);
            }

            return ChangeAsync(context, table =>
            {
                GitHubCapsBody caps = table.Caps ?? new GitHubCapsBody("write", "write");
                return table with { Caps = string.Equals(models, "local", StringComparison.Ordinal) ? caps with { Local = access } : caps with { Cloud = access } };
            }, token);
        });
        return command;
    }

    private static Option<string[]> ClassOption() => new("--class") { Description = ClassHelp, AllowMultipleArgumentsPerToken = false };

    /// <summary>The kinds of write and settings <paramref name="given"/> names, or null, said, when one names nothing.</summary>
    private static List<(GitHubActionClass Class, GitHubClassSetting Setting)>? Classes(CliContext context, string[]? given)
    {
        var changes = new List<(GitHubActionClass, GitHubClassSetting)>();
        foreach (string one in given ?? [])
        {
            string[] parts = one.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2)
            {
                context.Terminal.WriteError($"ag1s: '{Sanitizer.Clean(one)}' is not kind=setting; write it as merge=ask, for example.");
                return null;
            }

            if (GitHubClasses.ClassOf(parts[0]) is not { } actionClass || actionClass == GitHubActionClass.Read)
            {
                context.Terminal.WriteError($"ag1s: '{Sanitizer.Clean(parts[0])}' is not a kind of write: write {string.Join(", ", GitHubClasses.Writes.Select(GitHubClasses.Key))}.");
                return null;
            }

            if (GitHubClasses.SettingOf(parts[1]) is not { } setting)
            {
                context.Terminal.WriteError($"ag1s: '{Sanitizer.Clean(parts[1])}' is not a setting: write allowed, ask or off.");
                return null;
            }

            changes.Add((actionClass, setting));
        }

        return changes;
    }

    /// <summary>The settings <paramref name="current"/> names, each class not named at its default, with <paramref name="changes"/> made.</summary>
    private static IReadOnlyDictionary<string, string>? Merge(IReadOnlyDictionary<string, string>? current, List<(GitHubActionClass Class, GitHubClassSetting Setting)> changes)
    {
        if (changes.Count == 0)
        {
            return current;
        }

        GitHubClasses classes = GitHubClasses.Defaults;
        foreach ((string key, string word) in current ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            if (GitHubClasses.ClassOf(key) is { } actionClass && GitHubClasses.SettingOf(word) is { } setting)
            {
                classes = classes.With(actionClass, setting);
            }
        }

        foreach ((GitHubActionClass actionClass, GitHubClassSetting setting) in changes)
        {
            classes = classes.With(actionClass, setting);
        }

        return GitHubAccessBodies.WordsOf(classes);
    }

    private static bool Same(GitHubAccessRuleBody rule, string repository, string model) =>
        string.Equals(rule.Repository, repository, StringComparison.OrdinalIgnoreCase) && string.Equals(rule.Model, model, StringComparison.OrdinalIgnoreCase);

    private static Task<int> ChangeAsync(CliContext context, Func<GitHubAccessBody, GitHubAccessBody> change, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        GitHubAccessBody now = await link.CallAsync<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        GitHubAccessBody set = await link.CallAsync<GitHubAccessBody, GitHubAccessBody>(GitHubMethods.AccessSet, change(now) with { Explanation = null }, cancellationToken).ConfigureAwait(false);
        Write(context, set);
        return ExitCodes.Success;
    }, cancellationToken);

    private static void Write(CliContext context, GitHubAccessBody table)
    {
        context.Terminal.Write($"Every repository, every model: {Words(table.Default)}\n");
        foreach (GitHubAccessRuleBody rule in table.Rules)
        {
            context.Terminal.Write($"  {Name(rule)}: {Words(rule.Access)}\n");
        }

        context.Terminal.Write("Kinds of write under read and write (change one with --class kind=setting):\n");
        context.Terminal.Write($"  every repository, every model: {Settings(table.DefaultClasses)}\n");
        foreach (GitHubAccessRuleBody rule in table.Rules.Where(static rule => string.Equals(rule.Access, "write", StringComparison.Ordinal)))
        {
            context.Terminal.Write($"  {Name(rule)}: {Settings(rule.Classes)}\n");
        }

        context.Terminal.Write(table.Caps is { } caps && !(Is(caps.Local, "write") && Is(caps.Cloud, "write"))
            ? $"Never more than this, whatever a rule says: models on this PC {Capped(caps.Local)}; cloud models {Capped(caps.Cloud)}.\n"
            : "No cap: the rules alone decide. 'ag1s github access cap local read' would keep the models on this PC to reading.\n");
        if (table.Explanation is { } explanation)
        {
            context.Terminal.Write(Sanitizer.Clean(explanation) + "\n");
        }
    }

    private static string Name(GitHubAccessRuleBody rule)
    {
        string models = rule.Model switch
        {
            "*" => "every model",
            "local" => "local models",
            "cloud" => "cloud models",
            _ => Sanitizer.Clean(rule.Model),
        };
        string repositories = string.Equals(rule.Repository, "*", StringComparison.Ordinal) ? "every repository" : Sanitizer.Clean(rule.Repository);
        return $"{repositories}, {models}";
    }

    /// <summary>Every kind of write as <c>kind=setting</c>, as <c>--class</c> takes it; the defaults for a class not named.</summary>
    private static string Settings(IReadOnlyDictionary<string, string>? words)
    {
        IReadOnlyDictionary<string, string> named = words ?? new Dictionary<string, string>(StringComparer.Ordinal);
        return string.Join(", ", GitHubClasses.Writes.Select(actionClass =>
        {
            string key = GitHubClasses.Key(actionClass);
            string? word = named.FirstOrDefault(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
            return $"{key}={(GitHubClasses.SettingOf(word) is { } setting ? GitHubClasses.Word(setting) : GitHubClasses.Word(GitHubClasses.Defaults.Of(actionClass)))}";
        }));
    }

    private static bool Is(string word, string access) => string.Equals(word, access, StringComparison.Ordinal);

    private static string Capped(string access) => Is(access, "write") ? "read and write (no cap)" : Words(access);

    private static string Words(string access) => access switch
    {
        "none" => "no access",
        "read" => "read only",
        _ => "read and write",
    };
}
