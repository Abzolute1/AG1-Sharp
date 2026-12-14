using System.CommandLine;
using Ag1.Cli.Hosting;
using Ag1.Cli.Json;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s memory list|add|edit|archive|restore|forget|on|off</c> (owner memory of 2026-12-12): what the model is told about you, which it is given
/// with every message of every session, and what it keeps about one folder. Without <c>--workspace</c> a command is about you. Your own
/// writes ask nothing. <c>forget</c> deletes an entry for good: it is never given to a model again and cannot be restored, though the
/// journal's history keeps the earlier versions of the list, as it keeps everything. <c>archive</c> turns one entry off and <c>restore</c>
/// turns it on again; <c>off</c> and <c>on</c> turn all of them off or on at once, for every session from its next message, and with
/// <c>--folders</c> what models keep about folders.
/// </summary>
internal static class MemoryCommands
{
    /// <summary>The line every list about you starts with.</summary>
    public const string GivenLine = "Every active entry about you is given to the model with each message, in every session.";

    /// <summary>The line a list about you starts with while memories about you are off.</summary>
    public const string OffLine = "Memories about you are off: no entry is given to any model. They are kept; 'ag1s memory on' gives them again.";

    /// <summary>The line a folder's list starts with while notes about folders are off.</summary>
    public const string FoldersOffLine = "Notes about folders are off: none is given to any model. They are kept; 'ag1s memory on --folders' gives them again.";

    public static Command Create(CliContext context)
    {
        var command = new Command("memory", "What the model is told about you with every message, and what it keeps about a folder: list, add, edit, archive, restore or forget an entry.");
        command.Subcommands.Add(List(context));
        command.Subcommands.Add(Add(context));
        command.Subcommands.Add(Edit(context));
        command.Subcommands.Add(Change(context, "archive", "Turn an entry off: it is kept, but not given to the model until 'ag1s memory restore' turns it on again.", MemoryMethods.Archive, "turned off"));
        command.Subcommands.Add(Change(context, "restore", "Turn an entry that is off on again: the model is given it from the next message.", MemoryMethods.Restore, "turned on"));
        command.Subcommands.Add(Change(context, "forget", "Delete an entry for good: it is never given to a model again and cannot be restored.", MemoryMethods.Delete, "forgotten"));
        command.Subcommands.Add(Switch(context, on: false));
        command.Subcommands.Add(Switch(context, on: true));
        return command;
    }

    /// <summary><c>ag1s memory off|on [--folders]</c>: memories about you, or notes about folders, off or on for every session.</summary>
    private static Command Switch(CliContext context, bool on)
    {
        var folders = new Option<bool>("--folders") { Description = "Notes models keep about folders, instead of memories about you." };
        var command = new Command(on ? "on" : "off", on
            ? "Give the model memories about you again, in every session from its next message."
            : "Give no model memories about you, in any session from its next message. They are kept, and you can still add, edit and delete them.");
        command.Options.Add(folders);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            bool aboutFolders = parsed.GetValue(folders);
            SessionSettingsSetBody body = aboutFolders ? new SessionSettingsSetBody(FolderMemory: on) : new SessionSettingsSetBody(OwnerMemory: on);
            _ = await link.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, body, token).ConfigureAwait(false);
            string what = aboutFolders ? "Notes about folders" : "Memories about you";
            context.Terminal.Write(on
                ? $"{what} are on: every session gives them to the model from its next message.\n"
                : $"{what} are off: no session gives them to a model from its next message. They are kept.\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command List(CliContext context)
    {
        (Option<bool> user, Option<string?> workspace) = ScopeOptions();
        var all = new Option<bool>("--all") { Description = "List archived entries too." };
        var json = new Option<bool>("--json") { Description = "Print the list as one JSON document." };
        var command = new Command("list", "List the entries about you, or with --workspace those of a folder.");
        foreach (Option option in new Option[] { user, workspace, all, json })
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) => WithScopeAsync(context, parsed.GetValue(user), parsed.GetValue(workspace), async (link, scope) =>
        {
            MemoryListBody listed = await link.CallAsync<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, new MemoryScopeBody(scope.Id, parsed.GetValue(all)), token).ConfigureAwait(false);
            SessionSettingsBody settings = await link.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), token).ConfigureAwait(false);
            bool off = (scope.Id is null ? settings.OwnerMemory : settings.FolderMemory) == false;
            if (parsed.GetValue(json))
            {
                CliJson.Write(context.Terminal, Document(listed, scope) with { Off = off ? true : null }, CliJsonContext.Default.List);
                return ExitCodes.Success;
            }

            Print(context, listed, scope, off);
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Add(CliContext context)
    {
        (Option<bool> user, Option<string?> workspace) = ScopeOptions();
        var core = new Option<bool>("--core") { Description = "Give it core priority: it is listed first." };
        var text = new Argument<string>("text") { Description = "What to remember, in your words; at most 400 characters." };
        var command = new Command("add", "Add an entry about you, or with --workspace about a folder. The model is given it from its next message.");
        command.Arguments.Add(text);
        foreach (Option option in new Option[] { user, workspace, core })
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) => WithScopeAsync(context, parsed.GetValue(user), parsed.GetValue(workspace), async (link, scope) =>
        {
            MemoryListBody added = await link.CallAsync<MemoryAddBody, MemoryListBody>(MemoryMethods.Add, new MemoryAddBody(parsed.GetValue(text)!, scope.Id, parsed.GetValue(core) ? true : null), token).ConfigureAwait(false);
            context.Terminal.Write($"added  {added.Changed}  ({added.ActiveCount} of {added.MostActive} active)\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Edit(CliContext context)
    {
        (Option<bool> user, Option<string?> workspace) = ScopeOptions();
        var id = new Argument<string>("id") { Description = "The entry, mem_..., as 'ag1s memory list' shows it." };
        var text = new Argument<string>("text") { Description = "Its new text; at most 400 characters." };
        var command = new Command("edit", "Change the text of an entry.");
        command.Arguments.Add(id);
        command.Arguments.Add(text);
        command.Options.Add(user);
        command.Options.Add(workspace);
        command.SetAction((parsed, token) => WithScopeAsync(context, parsed.GetValue(user), parsed.GetValue(workspace), async (link, scope) =>
        {
            MemoryListBody edited = await link.CallAsync<MemoryEditBody, MemoryListBody>(MemoryMethods.Edit, new MemoryEditBody(parsed.GetValue(id)!, parsed.GetValue(text), WorkspaceId: scope.Id), token).ConfigureAwait(false);
            context.Terminal.Write($"edited  {edited.Changed}\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Change(CliContext context, string name, string description, string method, string done)
    {
        (Option<bool> user, Option<string?> workspace) = ScopeOptions();
        var id = new Argument<string>("id") { Description = "The entry, mem_..., as 'ag1s memory list --all' shows it." };
        var command = new Command(name, description);
        command.Arguments.Add(id);
        command.Options.Add(user);
        command.Options.Add(workspace);
        command.SetAction((parsed, token) => WithScopeAsync(context, parsed.GetValue(user), parsed.GetValue(workspace), async (link, scope) =>
        {
            MemoryListBody changed = await link.CallAsync<MemoryRefBody, MemoryListBody>(method, new MemoryRefBody(parsed.GetValue(id)!, scope.Id), token).ConfigureAwait(false);
            context.Terminal.Write($"{done}  {changed.Changed}  ({changed.ActiveCount} of {changed.MostActive} active)\n");
            if (string.Equals(method, MemoryMethods.Delete, StringComparison.Ordinal))
            {
                context.Terminal.WriteError("ag1s: " + MemoryMethods.DeleteNote);
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static (Option<bool> User, Option<string?> Workspace) ScopeOptions() => (
        new Option<bool>("--user") { Description = "The entries about you; the default." },
        new Option<string?>("--workspace") { Description = "The entries about this granted folder instead." });

    /// <summary>The list a command is about: yours, or a granted folder's.</summary>
    private sealed record Scope(WorkspaceId? Id, string? Folder);

    private static Task<int> WithScopeAsync(CliContext context, bool user, string? folder, Func<HostLink, Scope, Task<int>> work, CancellationToken cancellationToken)
    {
        if (user && folder is not null)
        {
            context.Terminal.WriteError("ag1s: give --user or --workspace, not both.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            if (folder is null)
            {
                return await work(link, new Scope(null, null)).ConfigureAwait(false);
            }

            return await Admin.FindWorkspaceAsync(context, link, folder, offerGrant: false, script: null, cancellationToken).ConfigureAwait(false) is { } found
                ? await work(link, new Scope(found.WorkspaceId, found.RootPath)).ConfigureAwait(false)
                : ExitCodes.Failure;
        }, cancellationToken);
    }

    private static void Print(CliContext context, MemoryListBody listed, Scope scope, bool off)
    {
        context.Terminal.Write(scope.Folder is null
            ? $"{(off ? OffLine : GivenLine)}\n{listed.ActiveCount} of {listed.MostActive} active.\n"
            : $"{(off ? FoldersOffLine + "\n" : string.Empty)}About {scope.Folder}: {listed.ActiveCount} of {listed.MostActive} active.\n");
        foreach (MemoryEntryBody entry in listed.Entries)
        {
            string state = entry.Active ? (entry.Core ? "core" : "    ") : "off ";
            string by = entry.By switch { "owner" => "by you    ", "model" => "by model  ", _ => "          " };
            context.Terminal.Write($"{entry.Id}  {state}  {Day(entry.UpdatedUtc)}  {by}{Sanitizer.Clean(entry.Text).ReplaceLineEndings(" ")}\n");
        }

        if (listed.Entries.Count == 0)
        {
            context.Terminal.WriteError(scope.Folder is null
                ? "ag1s: nothing is kept about you. Add an entry with:  ag1s memory add \"<text>\""
                : "ag1s: nothing is kept about this folder.");
        }
    }

    /// <summary>The day and minute an entry changed, from its UTC stamp.</summary>
    private static string Day(string stamp) => stamp.Length >= 16 ? stamp[..10] + " " + stamp[11..16] : stamp;

    private static MemoryJson.List Document(MemoryListBody listed, Scope scope) => new(
        CliJson.Version,
        scope.Id is null ? "user" : "workspace",
        listed.ActiveCount,
        listed.MostActive,
        [.. listed.Entries.Select(static entry => new MemoryJson.Entry(entry.Id, entry.Text, entry.Active ? "active" : "archived", entry.Core ? "core" : "normal", entry.Kind, entry.UpdatedUtc, entry.By))],
        scope.Id?.ToString(),
        scope.Folder);
}
