using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Connections → MCP servers against a scripted Host: the servers listed with how each runs and its tools' count, those turned off apart;
/// a server opened in place with its error output; Test with its times in words or its failure without the log's code; Remove with a
/// question first; adding a program or an address with secrets kept in the vault by reference, then tested; plain refusals; and a window
/// that is not the owner's changing nothing.
/// </summary>
public sealed class McpServersTests
{
    private const string Canary = "canary-mcp-0123456789abcdef";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (McpServersViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        ConnectionSamples.Install(host);
        return (new McpServersViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task The_servers_are_listed_with_how_each_runs_and_its_tools_and_those_turned_off_apart()
    {
        (McpServersViewModel page, _) = Make();
        Assert.True(page.IsLoading);

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(["notes", "team-wiki"], page.Servers.Select(static row => row.Name), StringComparer.Ordinal);
        McpServerRow notes = page.Servers[0];
        Assert.Equal(["A program on this PC", "notes-server.exe"], notes.Line, StringComparer.Ordinal);
        Assert.Equal("3 tools", notes.Count);
        Assert.Equal("\"C:\\Users\\Owner\\tools\\notes-server.exe\" --vault \"C:\\Users\\Owner\\Notes\"", notes.Command);
        Assert.StartsWith("Reads the folder it works in.", notes.Reach, StringComparison.Ordinal);
        Assert.Equal("Running in 1 session", notes.InUse);
        Assert.Equal(["Approved, runs without asking", "Approved, runs without asking", "Changed since you approved it, so it waits for your approval again"], notes.Tools.Select(static tool => tool.Words), StringComparer.Ordinal);
        McpServerRow wiki = page.Servers[1];
        Assert.Equal(["An address", "wiki.example.com"], wiki.Line, StringComparer.Ordinal);
        Assert.Equal(("2 tools", "https://wiki.example.com/mcp"), (wiki.Count, wiki.Command));
        McpServerRow old = Assert.Single(page.TurnedOff);
        Assert.Equal(["A program on this PC", "calendar-mcp.exe", "Turned off"], old.Line, StringComparer.Ordinal);
        Assert.Equal("It is turned off. Add it again to use it.", page.TestBlock(old));
        Assert.Equal(["my-app", "Notes"], page.FolderNames, StringComparer.Ordinal);
        Assert.Equal(string.Empty, page.ReadOnlyWords);
    }

    [Fact]
    public async Task No_server_is_the_empty_state_and_a_refused_read_says_why_in_plain_words()
    {
        var host = new SampleSettingsCalls();
        ConnectionSamples.Install(host);
        _ = host.On<EmptyBody, McpListBody>(UiMethods.McpList, _ => new McpListBody([]));
        var empty = new McpServersViewModel(host, new InlineUi());
        await empty.LoadAsync(Ct);
        Assert.True(empty.IsEmpty);
        Assert.StartsWith("An MCP server is a small program or web address that gives the agent extra tools", McpServersViewModel.WhatItIs, StringComparison.Ordinal);

        _ = host.Refuse(UiMethods.McpList, "The journal could not be read");
        var failed = new McpServersViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.Equal((true, "The journal could not be read."), (failed.IsFailed, failed.Problem));

        var older = new McpServersViewModel(new SampleSettingsCalls(), new InlineUi());
        await older.LoadAsync(Ct);
        Assert.StartsWith("The background service on this PC is older than this window", older.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Opening_a_server_reads_its_error_output_newest_last_and_a_test_says_how_it_went_in_words()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        McpServerRow notes = page.Servers[0];

        await page.ToggleAsync(notes, Ct);

        Assert.True(notes.IsOpen);
        Assert.Equal(McpSamples.NotesErrors, notes.ErrorText);
        Assert.EndsWith("using its file name", notes.ErrorText, StringComparison.Ordinal);
        Assert.Equal("What it wrote while running, newest last.", notes.ErrorWords);
        Assert.Contains((UiMethods.McpStderr, (object)new McpStderrBody("notes")), host.Sent);

        notes.FolderIndex = 1;
        await page.TestAsync(notes, Ct);

        Assert.Equal("Worked. It started in 0.84s and listed 3 tools in 0.21s.", notes.TestWords);
        Assert.Equal(StateTone.Fine, notes.TestTone);
        Assert.Contains((UiMethods.McpTest, (object)new McpTestBody("notes", FolderSamples.Folders[1].WorkspaceId)), host.Sent);
        Assert.Equal("Changed since you approved it, so it waits for your approval again", notes.Tools[2].Words);

        // An address is tested with no folder; its failure is said without the code the Host adds for its log.
        McpServerRow wiki = page.Servers[1];
        await page.TestAsync(wiki, Ct);
        Assert.Equal("Did not work. The server answered 401 Unauthorized: its token was refused.", wiki.TestWords);
        Assert.DoesNotContain("AG1-", wiki.TestWords, StringComparison.Ordinal);
        Assert.Equal(StateTone.Problem, wiki.TestTone);
        Assert.Equal(("2 tools", "Approved, asks you each time"), (wiki.Count, wiki.Tools[0].Words));
        Assert.Contains((UiMethods.McpTest, (object)new McpTestBody("team-wiki")), host.Sent);
        Assert.StartsWith("Nothing written yet.", wiki.ErrorWords, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_cannot_be_tested_without_a_granted_folder_and_a_refused_test_is_said_plainly()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        _ = host.On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => new WorkspaceListBody([]));
        await page.LoadAsync(Ct);
        McpServerRow notes = page.Servers[0];

        await page.TestAsync(notes, Ct);

        Assert.Equal("A program is tested in a folder it may work in. Grant one in Folders and tools first.", notes.TestWords);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.McpTest, StringComparison.Ordinal));

        _ = host.Refuse(UiMethods.McpTest, "The approval was not answered in time");
        await page.TestAsync(page.Servers[1], Ct);
        Assert.Equal(("The approval was not answered in time.", StateTone.Problem), (page.Servers[1].TestWords, page.Servers[1].TestTone));
    }

    [Fact]
    public async Task Remove_asks_first_then_the_server_is_turned_off_and_said_so()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        McpServerRow wiki = page.Servers[1];

        await page.RemoveAsync(wiki, Ct);
        Assert.True(wiki.IsRemoving);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.McpRemove, StringComparison.Ordinal));

        await page.RemoveAsync(wiki, Ct);

        Assert.Contains((UiMethods.McpRemove, (object)new McpRemoveBody("team-wiki")), host.Sent);
        Assert.Equal(["notes"], page.Servers.Select(static row => row.Name), StringComparer.Ordinal);
        Assert.Contains(page.TurnedOff, static row => string.Equals(row.Name, "team-wiki", StringComparison.Ordinal));
        Assert.Equal("team-wiki was removed. It no longer runs anywhere.", page.Note);
    }

    [Fact]
    public async Task A_program_is_added_with_its_variables_kept_in_the_vault_by_reference_then_tested()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.ToggleForm();
        McpAddForm form = page.Form;
        Assert.True(form.IsOpen);
        form.TestFolder = FolderSamples.Folders[1].WorkspaceId;
        (form.Name, form.Program, form.Arguments, form.MayChangeFiles) = ("tickets", "\"C:\\tools\\tickets mcp.exe\"", "--project \"Team Alpha\" --fast", true);
        await page.TestFormAsync([], Ct);
        Assert.Equal(FolderSamples.Folders[1].WorkspaceId, ((McpTestBody)host.Sent[^1].Body).WorkspaceId);
        McpSecretField token = form.AddSecret();
        token.Name = "TICKETS_TOKEN";
        _ = form.AddSecret();

        Assert.True(await page.AddAsync(["  " + Canary + "\r\n", string.Empty], Ct));

        var set = (SecretSetBody)host.Sent.Single(static sent => string.Equals(sent.Method, UiMethods.SecretSet, StringComparison.Ordinal)).Body;
        Assert.Equal("provider", set.Kind);
        Assert.True(set.ForMcpRegistration);
        Assert.StartsWith("mcp.tickets.tickets_token.", set.Name, StringComparison.Ordinal);
        Assert.All(set.ValueBase64.ToArray(), static b => Assert.Equal(0, b));
        McpRegisterBody added = (McpRegisterBody)host.Sent.Single(static sent => string.Equals(sent.Method, UiMethods.McpAdd, StringComparison.Ordinal)).Body;
        Assert.Null(added.Http);
        Assert.Equal(("tickets", "C:\\tools\\tickets mcp.exe", "T2"), (added.Stdio!.Name, added.Stdio.Executable, added.Stdio.Tier));
        Assert.Equal(["--project", "Team Alpha", "--fast"], added.Stdio.Arguments, StringComparer.Ordinal);
        Assert.Equal(set.Name, added.Stdio.Variables!["TICKETS_TOKEN"]);
        Assert.DoesNotContain(host.Sent, sent => sent.Body.ToString()!.Contains(Canary, StringComparison.Ordinal));

        McpServerRow row = page.Servers.Single(static row => string.Equals(row.Name, "tickets", StringComparison.Ordinal));
        Assert.True(row.IsOpen);
        Assert.Equal(1, row.FolderIndex);
        Assert.Equal(StateTone.Fine, row.TestTone);
        Assert.Equal((false, string.Empty), (form.IsOpen, form.Name));
        Assert.Equal("tickets was added. It is being tested now.", page.Note);
    }

    [Fact]
    public async Task An_address_is_added_with_its_headers_from_the_vault_and_a_form_that_cannot_be_sent_says_why()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.ToggleForm();
        McpAddForm form = page.Form;
        form.IsProgram = false;
        Assert.Equal(("Header", "Add a header"), (form.SecretLabel, form.AddSecretWords));

        form.Name = "Docs";
        Assert.False(await page.AddAsync([], Ct));
        Assert.StartsWith("Give it a short name of lower-case letters", form.Problem, StringComparison.Ordinal);
        form.Name = "docs";
        form.Address = "http://docs.example.com/mcp";
        Assert.False(await page.AddAsync([], Ct));
        Assert.StartsWith("The address starts with https://", form.Problem, StringComparison.Ordinal);
        form.Address = "https://docs.example.com/mcp";
        McpSecretField header = form.AddSecret();
        header.Name = "Authorization";
        Assert.False(await page.AddAsync(["short"], Ct));
        Assert.Equal("The value of Authorization is at least 8 characters. Paste it again.", form.Problem);
        Assert.DoesNotContain(host.Sent, static sent => sent.Method is UiMethods.SecretSet or UiMethods.McpAdd);

        Assert.True(await page.AddAsync(["Bearer " + Canary], Ct));

        McpRegisterBody added = (McpRegisterBody)host.Sent.Single(static sent => string.Equals(sent.Method, UiMethods.McpAdd, StringComparison.Ordinal)).Body;
        McpHeaderBody sentHeader = Assert.Single(added.Http!.Headers!);
        Assert.Equal(("Authorization", (string?)null), (sentHeader.Name, sentHeader.Prefix));
        Assert.StartsWith("mcp.docs.authorization.", sentHeader.Secret, StringComparison.Ordinal);
        Assert.Equal("https://docs.example.com/mcp", added.Http.Endpoint);
        Assert.Equal(["An address", "docs.example.com"], page.Servers.Single(static row => string.Equals(row.Name, "docs", StringComparison.Ordinal)).Line, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_registration_cleans_only_this_attempt_and_reports_a_refused_cleanup(bool approveCleanup)
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.ToggleForm();
        (page.Form.Name, page.Form.IsProgram, page.Form.Address) = ("docs", false, "https://example.org/mcp");
        page.Form.AddSecret().Name = "Authorization";
        _ = host.Refuse(UiMethods.McpAdd, "Registration denied", Domain.Errors.ErrorCodes.ActionDenied.Value);
        if (!approveCleanup)
        {
            _ = host.Refuse(UiMethods.SecretDelete, "Keep key");
        }

        Assert.False(await page.AddAsync([Canary], Ct));
        var set = (SecretSetBody)host.Sent.Single(static call => call.Method is UiMethods.SecretSet).Body;
        var removed = (SecretRefBody)host.Sent.Single(static call => call.Method is UiMethods.SecretDelete).Body;
        Assert.StartsWith("mcp.docs.authorization.", set.Name, StringComparison.Ordinal);
        Assert.Equal(set.Name, removed.Name);
        Assert.Equal(!approveCleanup, page.Form.Problem.Contains(set.Name, StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, page.Form.Problem, StringComparison.Ordinal);
        Assert.False(page.Form.IsBusy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lost_reply_cleans_only_keys_that_cannot_belong_to_a_registered_server(bool registering)
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.ToggleForm();
        (page.Form.Name, page.Form.IsProgram, page.Form.Address) = ("docs", false, "https://example.org/mcp");
        page.Form.AddSecret().Name = "Authorization";
        if (registering)
        {
            _ = host.On<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, static _ => throw new IOException("Lost reply"));
        }
        else
        {
            _ = host.On<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, static _ => throw new IOException("Lost reply"));
        }

        Assert.False(await page.AddAsync([Canary], Ct));
        var set = (SecretSetBody)host.Sent.Single(static call => call.Method is UiMethods.SecretSet).Body;
        if (registering)
        {
            Assert.DoesNotContain(host.Sent, static call => call.Method is UiMethods.SecretDelete);
            Assert.Contains(set.Name, page.Form.Problem, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain(host.Sent, static call => call.Method is UiMethods.McpAdd);
            var removed = (SecretRefBody)host.Sent.Single(static call => call.Method is UiMethods.SecretDelete).Body;
            Assert.Equal(set.Name, removed.Name);
        }

        Assert.DoesNotContain(Canary, page.Form.Problem, StringComparison.Ordinal);
        Assert.False(page.Form.IsBusy);
    }

    [Fact]
    public async Task A_refused_add_keeps_the_form_open_with_the_reason_in_plain_words()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        _ = host.Refuse(UiMethods.McpAdd, "A stdio server's executable is an absolute path to an existing file");
        page.ToggleForm();
        (page.Form.Name, page.Form.Program) = ("gone", "C:\\tools\\gone.exe");

        Assert.False(await page.AddAsync([], Ct));

        Assert.Equal("Nothing was added. A stdio server's executable is an absolute path to an existing file.", page.Form.Problem);
        Assert.True(page.Form.IsOpen);
        Assert.Equal("gone", page.Form.Name);
        Assert.DoesNotContain(page.Servers, static row => string.Equals(row.Name, "gone", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_sees_the_servers_and_changes_or_reads_nothing_more()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = Make(owner: false);
        await page.LoadAsync(Ct);
        McpServerRow notes = page.Servers[0];

        await page.ToggleAsync(notes, Ct);
        await page.TestAsync(notes, Ct);
        await page.RemoveAsync(notes, Ct);
        await page.RemoveAsync(notes, Ct);
        page.ToggleForm();
        (page.Form.Name, page.Form.Program) = ("x", "C:\\x.exe");
        Assert.False(await page.AddAsync([], Ct));

        Assert.False(page.CanChange);
        Assert.Equal("Only the owner's window can add, test or remove servers. This window shows them.", page.ReadOnlyWords);
        Assert.Equal("Only the owner's window can test a server.", notes.TestWords);
        Assert.Equal([UiMethods.McpList, UiMethods.WorkspaceList], host.Sent.Select(static sent => sent.Method), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(true, "NOTES_KEY", "notes_key")]
    [InlineData(true, "NOTES_KEY", "NOTES_KEY")]
    [InlineData(false, "Authorization", "AUTHORIZATION")]
    public void Ambiguous_secret_names_are_rejected_before_saving(bool program, string first, string second)
    {
        var form = new McpAddForm { Name = "notes", IsProgram = program, Program = @"C:\tools\notes.exe", Address = "https://example.com" };
        form.AddSecret().Name = first;
        form.AddSecret().Name = second;
        Assert.Contains("only once", form.Check(["test-value", "another-value"]), StringComparison.Ordinal);
    }

    [Fact]
    public void Program_arguments_preserve_literal_quotes_and_trailing_slashes_and_reject_an_unfinished_quote()
    {
        Assert.Equal(["--json", "{\"a\":1}", @"C:\two words\"], McpAddForm.Split("--json \"{\\\"a\\\":1}\" \"C:\\two words\\\\\""), StringComparer.Ordinal);
        var form = new McpAddForm { Name = "notes", IsProgram = true, Program = @"C:\tools\notes.exe", Arguments = "--label \"unfinished" };
        Assert.Contains("quote", form.Check([]), StringComparison.Ordinal);
    }

    [Fact]
    public void Arguments_split_as_a_command_line_does_and_a_secrets_vault_name_is_one_the_vault_takes()
    {
        Assert.Equal(["a", "b c", "", "d"], McpAddForm.Split(" a \"b c\" \"\" d "), StringComparer.Ordinal);
        Assert.Empty(McpAddForm.Split("   "));
        var form = new McpAddForm { Name = "my-tool" };
        McpSecretField field = form.AddSecret();
        field.Name = "X-Api Key!";
        Assert.Equal("mcp.my-tool.x-api-key-", form.Reference(field));
        Assert.Null(Ag1.Domain.Secrets.SecretNames.Refusal("provider", form.Reference(field)));
    }
}
