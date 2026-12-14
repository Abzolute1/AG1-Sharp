using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s skill list|show|install|enable|disable|remove|folders</c> (skills of 2026-12-10): the skills the owner installed into AG1's
/// store, or that are in the owner's own or an approved workspace's skill folders, and which of them a model is given. A skill is
/// installed disabled; enabled, it is served only while its folder is as it was then, and a list says which changed and which files did,
/// so the owner can look before enabling it again.
/// </summary>
internal static class SkillCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("skill", "List, show, install, enable, disable and remove the skills a model may read.");
        var list = new Command("list", "List the skills, each with its state: enabled, disabled, changed since it was enabled, or unusable.");
        list.SetAction((_, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            WriteList(context, await link.CallAsync<EmptyBody, SkillListBody>(SkillMethods.List, new EmptyBody(), token).ConfigureAwait(false));
            return ExitCodes.Success;
        }, token));
        command.Subcommands.Add(list);
        command.Subcommands.Add(Named(context, "show", "Show a skill in full: its fields, what AG1 does not act on, its files and its instructions.", SkillMethods.Show));
        command.Subcommands.Add(Named(context, "enable", "Enable a skill as its folder is now, so that a model is given it.", SkillMethods.Enable));
        command.Subcommands.Add(Named(context, "disable", "Disable a skill; its folder stays.", SkillMethods.Disable));
        command.Subcommands.Add(Named(context, "remove", "Delete a skill from AG1's store.", SkillMethods.Remove));
        command.Subcommands.Add(Install(context));
        command.Subcommands.Add(Folders(context));
        return command;
    }

    private static Command Folders(CliContext context)
    {
        var user = new Option<string?>("--user") { Description = "on or off: list the skills of your own ~/.claude/skills and ~/.agents/skills." };
        user.AcceptOnlyFromAmong("on", "off");
        var approve = new Option<string?>("--approve") { Description = "A workspace whose .claude/skills and .agents/skills are to be listed." };
        var withdraw = new Option<string?>("--withdraw") { Description = "A workspace whose skill folders are no longer to be listed." };
        var command = new Command("folders", "Choose which folders besides AG1's store skills are listed from; a skill of any of them is given to a model only once you enable it.");
        command.Options.Add(user);
        command.Options.Add(approve);
        command.Options.Add(withdraw);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            var request = new SkillFoldersBody(
                parsed.GetValue(user) is { } on ? string.Equals(on, "on", StringComparison.Ordinal) : null,
                parsed.GetValue(approve) is { } approved ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(approved)) : null,
                parsed.GetValue(withdraw) is { } withdrawn ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(withdrawn)) : null);
            WriteList(context, await link.CallAsync<SkillFoldersBody, SkillListBody>(SkillMethods.Folders, request, token).ConfigureAwait(false));
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Install(CliContext context)
    {
        var path = new Argument<string>("path") { Description = "The skill's folder, which holds its SKILL.md, or the SKILL.md itself." };
        var replace = new Option<bool>("--replace") { Description = "Replace an installed skill of the same name; it must then be enabled again." };
        var command = new Command("install", "Copy a skill's folder into AG1's store. It is not enabled until you enable it.");
        command.Arguments.Add(path);
        command.Options.Add(replace);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parsed.GetValue(path)!));
            SkillShowBody installed = await link.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(full, parsed.GetValue(replace) ? true : null), token).ConfigureAwait(false);
            Say(context, $"installed  {installed.Skill.Name}  {installed.Folder}\n");
            WriteNotes(context, installed.Notes);
            Say(context, string.Equals(installed.Skill.State, SkillMethods.Enabled, StringComparison.Ordinal)
                ? "It is enabled: its folder is as it was when it was enabled.\n"
                : $"Read it with:  ag1s skill show {installed.Skill.Name}\nEnable it with:  ag1s skill enable {installed.Skill.Name}\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Named(CliContext context, string verb, string description, string method)
    {
        var name = new Argument<string>("name") { Description = "The skill's name, as 'ag1s skill list' shows it." };
        var from = new Option<string?>("--from") { Description = "Its source, ag1, project or user, when more than one skill has the name." };
        var command = new Command(verb, description);
        command.Arguments.Add(name);
        if (method is SkillMethods.Show or SkillMethods.Enable)
        {
            command.Options.Add(from);
        }

        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            var request = new SkillRefBody(parsed.GetValue(name)!, parsed.GetValue(from));
            if (method is SkillMethods.Disable or SkillMethods.Remove)
            {
                await link.CallAsync<SkillRefBody, SkillListBody>(method, request, token).ConfigureAwait(false);
                Say(context, $"{(string.Equals(method, SkillMethods.Disable, StringComparison.Ordinal) ? "disabled" : "removed")}  {request.Name}\n");
                return ExitCodes.Success;
            }

            SkillShowBody skill = await link.CallAsync<SkillRefBody, SkillShowBody>(method, request, token).ConfigureAwait(false);
            if (string.Equals(method, SkillMethods.Enable, StringComparison.Ordinal))
            {
                Say(context, $"enabled  {skill.Skill.Name}  from {skill.Skill.Source}  {skill.Digest}\n");
                return ExitCodes.Success;
            }

            WriteShow(context, skill);
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static void WriteList(CliContext context, SkillListBody listed)
    {
        foreach (SkillSummaryBody skill in listed.Skills)
        {
            Say(context, $"{skill.Name,-28} {skill.State,-9} {skill.Source,-8} {Short(skill.Problem ?? skill.Description)}\n");
            foreach (string line in (skill.ChangedFiles ?? []).Concat(skill.Note is { } note ? [note] : []))
            {
                Say(context, $"{string.Empty,-47} {line}\n");
            }
        }

        foreach (string project in listed.Projects ?? [])
        {
            Say(context, $"Listed from the approved workspace {project}.\n");
        }

        foreach (string unlisted in listed.Unlisted ?? [])
        {
            Say(context, $"Your own skill folder {unlisted} is not listed; list it with 'ag1s skill folders --user on'.\n");
        }

        if (listed.Skills.Count == 0)
        {
            context.Terminal.WriteError($"ag1s: no skill is installed. Install one with:  ag1s skill install <folder>  (they are kept in {listed.Store})");
        }
        else if (listed.Skills.Any(static skill => string.Equals(skill.State, SkillMethods.Changed, StringComparison.Ordinal) && !string.Equals(skill.Source, SkillMethods.Bundled, StringComparison.Ordinal)))
        {
            Say(context, "A changed skill is not given to a model. Look at it with 'ag1s skill show <name>', then enable it again with 'ag1s skill enable <name>'.\n");
        }
    }

    private static void WriteShow(CliContext context, SkillShowBody shown)
    {
        SkillSummaryBody skill = shown.Skill;
        Say(context, $"{skill.Name}  {skill.State}\n{shown.Folder}\n");
        Say(context, skill.Problem is { } problem ? $"unusable: {problem}\n" : $"description: {skill.Description}\n");
        Say(context, $"model reads it: {(skill.ModelInvocable ? "yes" : "no")}; you can invoke it with /{skill.Name}: {(skill.UserInvocable ? "yes" : "no")}{(skill.ArgumentHint is { } hint ? " " + hint : string.Empty)}\n");
        foreach ((string label, string? value) in (ReadOnlySpan<(string, string?)>)[("license", shown.License), ("compatibility", shown.Compatibility), ("digest", shown.Digest)])
        {
            if (value is not null)
            {
                Say(context, $"{label}: {value}\n");
            }
        }

        foreach (string file in skill.ChangedFiles ?? [])
        {
            Say(context, $"changed since enabled: {file}\n");
        }

        WriteNotes(context, shown.Notes);
        Say(context, string.Create(CultureInfo.InvariantCulture, $"files ({shown.Files.Count}):\n"));
        foreach (SkillFileBody file in shown.Files)
        {
            Say(context, string.Create(CultureInfo.InvariantCulture, $"  {file.Path}  {file.Bytes:N0} bytes\n"));
        }

        if (shown.Body is { } body)
        {
            Say(context, $"\n{body}\n");
        }
    }

    private static void WriteNotes(CliContext context, IReadOnlyList<string> notes)
    {
        foreach (string note in notes)
        {
            Say(context, $"note: {note}\n");
        }
    }

    /// <summary>Writes text a skill's author wrote, with any terminal control sequence removed.</summary>
    private static void Say(CliContext context, string text) => context.Terminal.Write(Sanitizer.Clean(text));

    private static string Short(string text) => text.Length <= 100 ? text : string.Concat(text.AsSpan(0, 99), "…");
}
