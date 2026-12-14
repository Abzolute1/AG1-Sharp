using System.Text.Json;
using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s memory</c> (owner memory of 2026-12-12): the owner adds, lists, edits, archives, restores and forgets what the model is told about
/// them, and lists a granted folder's entries; forgetting says plainly that the journal's history still holds the earlier lists.
/// </summary>
public sealed class MemoryCommandsTests
{
    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }

    [Fact]
    public async Task The_owner_adds_edits_archives_restores_and_forgets_an_entry_about_them()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int added, ScriptedTerminal add) = await AgAsync(bench, "memory", "add", "Answer in British English.");
        string id = add.MainScreen.Split("  ")[1];
        (int edited, _) = await AgAsync(bench, "memory", "edit", id, "Answer in British English, briefly.");
        (_, ScriptedTerminal listed) = await AgAsync(bench, "memory", "list");
        (int archived, _) = await AgAsync(bench, "memory", "archive", id);
        (_, ScriptedTerminal active) = await AgAsync(bench, "memory", "list");
        (_, ScriptedTerminal all) = await AgAsync(bench, "memory", "list", "--all", "--json");
        (int restored, _) = await AgAsync(bench, "memory", "restore", id);
        (int forgot, ScriptedTerminal forget) = await AgAsync(bench, "memory", "forget", id);
        (_, ScriptedTerminal after) = await AgAsync(bench, "memory", "list", "--all");
        (int again, ScriptedTerminal missing) = await AgAsync(bench, "memory", "restore", id);
        (int both, ScriptedTerminal usage) = await AgAsync(bench, "memory", "list", "--user", "--workspace", bench.NewDirectory());

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (added, edited, archived, restored, forgot));
        Assert.StartsWith("added  mem_", add.MainScreen, StringComparison.Ordinal);
        Assert.Contains("(1 of 40 active)", add.MainScreen, StringComparison.Ordinal);
        Assert.StartsWith(MemoryCommands.GivenLine + "\n1 of 40 active.\n" + id, listed.MainScreen, StringComparison.Ordinal);
        Assert.Contains("by you    Answer in British English, briefly.", listed.MainScreen, StringComparison.Ordinal);
        Assert.DoesNotContain(id, active.MainScreen, StringComparison.Ordinal);
        using (JsonDocument document = JsonDocument.Parse(all.MainScreen))
        {
            JsonElement entry = document.RootElement.GetProperty("entries")[0];
            Assert.Equal((1, "user", 0), (document.RootElement.GetProperty("version").GetInt32(), document.RootElement.GetProperty("scope").GetString(), document.RootElement.GetProperty("active").GetInt32()));
            Assert.Equal((id, "archived", "owner"), (entry.GetProperty("id").GetString(), entry.GetProperty("state").GetString(), entry.GetProperty("by").GetString()));
        }

        Assert.StartsWith("forgotten  " + id, forget.MainScreen, StringComparison.Ordinal);
        Assert.Equal("ag1s: " + MemoryMethods.DeleteNote, Assert.Single(forget.Errors));
        Assert.DoesNotContain(id, after.MainScreen, StringComparison.Ordinal);
        Assert.Contains("nothing is kept about you", Assert.Single(after.Errors), StringComparison.Ordinal);
        Assert.Equal((ExitCodes.Failure, ExitCodes.Usage), (again, both));
        Assert.Contains(id, Assert.Single(missing.Errors), StringComparison.Ordinal);
        Assert.Equal("ag1s: give --user or --workspace, not both.", Assert.Single(usage.Errors));
    }

    [Fact]
    public async Task A_granted_folders_entries_are_kept_apart_from_those_about_the_owner()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        (int granted, _) = await AgAsync(bench, "workspace", "grant", root);

        (int added, _) = await AgAsync(bench, "memory", "add", "--workspace", root, "Tests run with make test.");
        (_, ScriptedTerminal folder) = await AgAsync(bench, "memory", "list", "--workspace", root);
        (_, ScriptedTerminal mine) = await AgAsync(bench, "memory", "list");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (granted, added));
        Assert.StartsWith($"About {Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))}: 1 of 40 active.\n", folder.MainScreen, StringComparison.Ordinal);
        Assert.Contains("Tests run with make test.", folder.MainScreen, StringComparison.Ordinal);
        Assert.DoesNotContain("make test", mine.MainScreen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Memories_about_the_owner_and_notes_about_folders_are_turned_off_and_on_and_the_list_says_so()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await AgAsync(bench, "memory", "add", "Answer in British English.");

        (int off, ScriptedTerminal turnedOff) = await AgAsync(bench, "memory", "off");
        (_, ScriptedTerminal listed) = await AgAsync(bench, "memory", "list");
        (_, ScriptedTerminal json) = await AgAsync(bench, "memory", "list", "--json");
        (int folders, ScriptedTerminal foldersOff) = await AgAsync(bench, "memory", "off", "--folders");
        SessionSettingsBody both = await (await bench.ConnectAsync()).CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        (int on, ScriptedTerminal turnedOn) = await AgAsync(bench, "memory", "on");
        (_, ScriptedTerminal again) = await AgAsync(bench, "memory", "list");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (off, folders, on));
        Assert.StartsWith("Memories about you are off", turnedOff.MainScreen, StringComparison.Ordinal);
        Assert.StartsWith("Notes about folders are off", foldersOff.MainScreen, StringComparison.Ordinal);
        Assert.StartsWith("Memories about you are on", turnedOn.MainScreen, StringComparison.Ordinal);
        Assert.StartsWith(MemoryCommands.OffLine + "\n", listed.MainScreen, StringComparison.Ordinal);
        Assert.Contains("Answer in British English.", listed.MainScreen, StringComparison.Ordinal);
        using (JsonDocument document = JsonDocument.Parse(json.MainScreen))
        {
            Assert.True(document.RootElement.GetProperty("off").GetBoolean());
        }

        Assert.Equal(((bool?)false, (bool?)false), (both.OwnerMemory, both.FolderMemory));
        Assert.StartsWith(MemoryCommands.GivenLine + "\n", again.MainScreen, StringComparison.Ordinal);
    }
}
