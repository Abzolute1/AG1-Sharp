using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.EndToEnd;

/// <summary>
/// AC-6.05 (P6.4 contract 5; plan revision 90, design notes C35): the owner sets a provider's key
/// through <c>secret.set</c>, the Host's own vault keeps it, and the Host sends it with every model request of a real
/// turn. No frame the Host sent to a client, no event of the journal and no file of the data directory holds the value,
/// as UTF-8, UTF-16 or base64; the journal records only that it was set and deleted, with its fingerprint.
/// </summary>
public sealed class VaultTurnTests : IAsyncDisposable
{
    private const string Canary = "canary-ac605-7f3e-0123456789abcdef";
    private readonly FixtureServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Theory]
    [InlineData("interrupted", false)]
    [InlineData("registered", true)]
    [InlineData("replaced", true)]
    [InlineData("ordinary", true)]
    public async Task A_manual_mcp_secret_survives_a_restart_only_if_claimed_replaced_or_not_temporary(string outcome, bool present)
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        const string name = "mcp.remote.authorization.1b7e6f9e572840dfb8716bc46a7aaca7";
        var key = new SecretRefBody("provider", name);
        var body = new SecretSetBody(key.Kind, name, Encoding.UTF8.GetBytes(Canary))
        {
            ForMcpRegistration = !string.Equals(outcome, "ordinary", StringComparison.Ordinal),
        };
        SecretStatusBody expected = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, body);
        string receipt = Path.Combine(bench.Options.DataDirectory, "mcp-pending", name + ".pending");
        if (body.ForMcpRegistration == true)
        {
            Assert.True(File.Exists(receipt));
            Assert.Empty(Leaks(await File.ReadAllBytesAsync(receipt, Ct)));
        }

        if (string.Equals(outcome, "registered", StringComparison.Ordinal))
        {
            var remote = new McpHttpBody("remote", "https://mcp.example.com/rpc", [new McpHeaderBody("Authorization", name, "Bearer ")]);
            _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(null, remote));
            Assert.False(File.Exists(receipt));
        }
        else if (string.Equals(outcome, "replaced", StringComparison.Ordinal))
        {
            expected = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody(key.Kind, name, Encoding.UTF8.GetBytes(Canary + "-owner")));
        }

        await bench.CrashAndRestartAsync();
        TestClient reopened = await bench.ConnectAsync();
        SecretStatusBody recovered = await reopened.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key);
        Assert.Equal(present, recovered.Present);
        Assert.Equal(present ? expected.Fingerprint8 : null, recovered.Fingerprint8);
        Assert.False(File.Exists(receipt));
    }

    [Theory]
    [InlineData("github-token", false)]
    [InlineData("mcp.remote.key", false)]
    [InlineData("mcp.remote.key.1b7e6f9e572840dfb8716bc46a7aaca7", true)]
    public async Task A_setup_key_cannot_target_an_ordinary_name_or_replace_a_saved_value(string name, bool exists)
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        var key = new SecretRefBody("provider", name);
        if (exists)
        {
            _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody(key.Kind, name, Encoding.UTF8.GetBytes(Canary)));
        }

        SecretStatusBody before = await owner.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key);
        var proposed = new SecretSetBody(key.Kind, name, Encoding.UTF8.GetBytes(Canary + "-temp")) { ForMcpRegistration = true };
        Assert.Equal(ErrorCodes.McpRegistrationInvalid.Value, await RefusedAsync(() => owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, proposed)));
        Assert.Equal(before, await owner.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key));
        Assert.Equal(exists ? 1 : 0, owner.ControlQuestions.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_late_confirmation_cannot_change_a_key_that_another_window_just_replaced(bool delete)
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient first = await bench.ConnectAsync();
        TestClient second = await bench.ConnectAsync();
        var key = new SecretRefBody("provider", "example");
        SecretSetBody Set(string text) => new(key.Kind, key.Name, Encoding.UTF8.GetBytes(text));
        SecretStatusBody original = await second.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, Set(Canary));
        first.OnControlQuestion = static _ => null;
        Task<SecretStatusBody> changing = delete
            ? first.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, key)
            : first.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, Set(Canary + "-first"));
        await first.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true, changing);
        ApprovalRequestedBody question = Assert.Single(first.ControlQuestions);
        SecretStatusBody latest = await second.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, Set(Canary + "-second"));
        Assert.NotEqual(original, latest);
        var answer = new ApprovalAnswerBody(question.ApprovalId, question.ActionDigest, ApprovalDecision.Approve, question.DisplayDigests());
        _ = await first.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer);

        Assert.Equal(ErrorCodes.ApprovalStale.Value, await RefusedAsync(() => changing));
        Assert.Equal(latest, await second.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key));
        Assert.Equal(2, (await bench.EventsAsync()).OfType<SecretSet>().Count());
        Assert.Empty((await bench.EventsAsync()).OfType<SecretDeleted>());
    }

    [Fact]
    public async Task A_key_the_owner_sets_is_sent_by_the_Host_and_no_frame_event_or_file_holds_it()
    {
        FixtureConnector connector = new(_server);
        var resolver = new ScriptedResolver();
        foreach (IReadOnlyList<Ag1.Contracts.Model.ModelEvent> _ in FirstTurnScript.Answers)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        _server.Respond(EndToEndFixtures.Responder(ProviderProtocol.Anthropic, FirstTurnScript.Name));
        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, connector, Vault: null, []));
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "alpha\nbeta\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await owner.SubscribeAsync();
        var key = new SecretRefBody("provider", "anthropic");

        SecretStatusBody before = await automation.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key);
        SecretStatusBody set = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", Encoding.UTF8.GetBytes(Canary)));
        SecretStatusBody seen = await automation.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key);
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write the notes into NOTES.md.");
        SecretStatusBody deleted = await owner.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, key);
        SecretStatusBody after = await automation.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key);
        string refused = await RefusedAsync(() => owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", "short"u8.ToArray())));

        Assert.Equal(new SecretStatusBody("provider", "anthropic", false), before);
        Assert.True(set.Present);
        Assert.Matches("^[0-9a-f]{8}$", set.Fingerprint8);
        Assert.Equal(set, seen);
        Assert.Equal((TurnOutcome.EndTurn, FirstTurnScript.Answer), (result.Outcome, result.FinalText));
        FixtureRequest[] sent = [.. _server.Requests.Where(static request => !string.Equals(request.Target, "/tokenize", StringComparison.Ordinal))];
        Assert.Equal(FirstTurnScript.Answers.Count, sent.Length);
        Assert.All(sent, static request => Assert.Equal(Canary, request.Header("x-api-key")));
        Assert.Equal((false, false), (deleted.Present, after.Present));
        Assert.Equal(ErrorCodes.SecretInvalid.Value, refused);

        // Each change was asked of the owner (SI-11), showing the fingerprint and never the value; the short one asked nothing.
        Assert.Equal([ApprovalSubjects.SecretSet, ApprovalSubjects.SecretDelete], owner.ControlQuestions.Select(static asked => asked.Subject), StringComparer.Ordinal);
        Assert.All(owner.ControlQuestions, asked => Assert.Contains(asked.Fields, field => string.Equals(field.Label, "Fingerprint", StringComparison.Ordinal) && field.Value.StartsWith(set.Fingerprint8!, StringComparison.Ordinal)));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal([new SecretSet("provider", "anthropic", set.Fingerprint8!)], events.OfType<SecretSet>());
        Assert.Equal([new SecretDeleted("provider", "anthropic")], events.OfType<SecretDeleted>());
        Assert.Contains(owner.Events, static frame => string.Equals(frame.Method, UiMethods.JournalEvent, StringComparison.Ordinal) && frame.Body!.Value.GetRawText().Contains(EventTypes.SecretSet, StringComparison.Ordinal));

        string[] frames = [.. owner.Events.Concat(automation.Events).Select(static frame => frame.Body?.GetRawText() ?? string.Empty), before.ToString(), set.ToString(), seen.ToString(), deleted.ToString(), after.ToString()];
        Assert.All(frames, static frame => Assert.Empty(Leaks(Encoding.UTF8.GetBytes(frame))));

        await bench.StopAsync();
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, Ct);
        Assert.True(verified.IsValid, verified.Detail);
        string[] files = Directory.GetFiles(bench.Options.DataDirectory, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        Assert.All(files, static file => Assert.True(Leaks(File.ReadAllBytes(file)).Count == 0, $"{file} holds the key"));
    }

    [Fact]
    public async Task A_key_the_owner_refuses_in_the_dialog_is_not_stored()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);
        var key = new SecretRefBody("provider", "anthropic");

        string denied = await RefusedAsync(() => owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", Encoding.UTF8.GetBytes(Canary))));
        SecretStatusBody after = await owner.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, key);
        SecretStatusBody deleted = await owner.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, key);

        Assert.NotEqual(string.Empty, denied, StringComparer.Ordinal);
        Assert.False(after.Present);
        Assert.False(deleted.Present);
        Assert.Equal([ApprovalSubjects.SecretSet], owner.ControlQuestions.Select(static asked => asked.Subject), StringComparer.Ordinal);
        Assert.Empty((await bench.EventsAsync()).OfType<SecretSet>());
    }

    /// <summary>The forms of the canary found in <paramref name="bytes"/>.</summary>
    private static List<string> Leaks(byte[] bytes)
    {
        (string Name, byte[] Form)[] forms =
        [
            ("utf-8", Encoding.UTF8.GetBytes(Canary)),
            ("utf-16", Encoding.Unicode.GetBytes(Canary)),
            ("base64", Encoding.ASCII.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes(Canary)))),
        ];
        return [.. forms.Where(form => bytes.AsSpan().IndexOf(form.Form) >= 0).Select(static form => form.Name)];
    }

    private static async Task<string> RefusedAsync(Func<Task> call)
    {
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(call);
        return refused.Code;
    }
}
