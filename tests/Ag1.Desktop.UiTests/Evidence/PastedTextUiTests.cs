using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// A long paste as a document on the message (row D-P8-120), in an unseen window driven only through UI Automation and the debug build's
/// paste probe, never the clipboard of the session the owner works in: a paste over 20 lines joins the attached row as "Pasted text" with
/// its size and a shorter one is typed; Ctrl+Shift+V's path types a long one; "Put into the message as text" moves one into the input; ×
/// takes one off with its kept copy; what is sent is the typed words with the paste after them, and the owner's message shows the words
/// and the paste as a quiet row that opens its text. The capture is kept in <c>artifacts/polish</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PastedTextUiTests
{
    private const string Pasted = "composer.attachments.pasted";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Lines(int count, string word) => string.Join("\n", Enumerable.Range(1, count).Select(n => word + " " + n));

    [Fact]
    public async Task A_long_paste_is_a_document_on_the_message_sent_as_the_owners_words_and_folded_in_the_transcript()
    {
        // The composer sends only for a chat with a model, set up as GoalUiTests does: a key kept, unchecked, in this offline Host's own
        // vault; the session's transcript answers. The app's temporary folder is the test's own, so the kept pastes are the test's.
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionInAsync("paste-folder", DesktopHost.Script(ModelScript.Say("Read both.")));
        TestClient owner = await host.OwnerClientAsync();
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", Ag1.Domain.Ids.SessionId.Parse(session), "high"));
        string data = host.Options.DataDirectory;
        string temp = Directory.CreateDirectory(Path.Combine(data, "tmp")).FullName;
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_PASTE_PROBE"] = "1", ["TMP"] = temp, ["TEMP"] = temp };
        await using DesktopApp app = await DesktopApp.LaunchAsync(data, unseen: true, environment, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        Element composer = await app.ElementAsync("composer.input", Ct);
        string kept = Path.Combine(temp, "AG1 Sharp", "pasted");

        // "Put into the message as text" moves a document into the input and takes it off.
        await PasteAsync(app, data, "1.paste", Lines(25, "moved"), "Pasted text, 25 lines");
        Probe(data, "2.inline", string.Empty);
        await app.Uia.UntilAsync(() => composer.ValueText.Contains("moved 25", StringComparison.Ordinal) && Rows(app).Count == 0 ? composer : null, TimeSpan.FromSeconds(30), "the paste in the input", Ct);
        composer.SetValue(string.Empty);

        await PasteAsync(app, data, "3.paste", Lines(240, "log"), "Pasted text, 240 lines");
        await PasteAsync(app, data, "4.paste", Lines(30, "config"), "Pasted text 2, 30 lines");
        Assert.Equal(2, Directory.GetFiles(kept, "Pasted text *.txt").Length);

        // A short paste is typed; Ctrl+Shift+V types a long one.
        Probe(data, "5.paste", "short words");
        Probe(data, "6.plain", Lines(22, "plain"));
        await app.Uia.UntilAsync(() => composer.ValueText.Contains("plain 22", StringComparison.Ordinal) && composer.ValueText.Contains("short words", StringComparison.Ordinal) ? composer : null, TimeSpan.FromSeconds(30), "the typed pastes", Ct);
        Assert.Equal(2, Rows(app).Count);
        composer.SetValue("Compare these.");
        Keep(app, "composer-pasted-text");

        // × takes the second off with its kept copy.
        Element.Visible(app.Uia, app.Window).Single(static element => string.Equals(element.Name, "Remove Pasted text 2 from the message", StringComparison.Ordinal)).Invoke();
        await app.UntilAsync(static visible => visible.Count(static element => string.Equals(element.AutomationId, Pasted, StringComparison.Ordinal)) == 1, "one paste left", Ct);
        Assert.Single(Directory.GetFiles(kept, "Pasted text *.txt"));

        (await app.ElementAsync("composer.send", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Read both.", StringComparison.Ordinal)), "the model's answer", Ct);
        var read = new ConversationReadBody(Ag1.Domain.Ids.SessionId.Parse(session), MaxTurns: 10);
        ConversationBody conversation = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, read);
        Assert.Equal("Compare these.\n\n" + Lines(240, "log"), Assert.Single(conversation.Turns).Prompt);

        IReadOnlyList<Element> shown = Element.Visible(app.Uia, app.Window);
        Assert.Contains(shown, static element => string.Equals(element.Name, "Compare these.", StringComparison.Ordinal) && element.AutomationId.StartsWith("conversation.prompt.trn_", StringComparison.Ordinal));
        Element row = Assert.Single(shown, static element => element.AutomationId.EndsWith(".pasted.0", StringComparison.Ordinal));
        Assert.Equal("Pasted text, 240 lines. Open to read it", row.Name);
        Assert.DoesNotContain(shown, static element => element.Name.Contains("log 120", StringComparison.Ordinal));
        row.Invoke();
        await app.ElementAsync("pasted.view", Ct);
        Keep(app, "transcript-pasted-text");
    }

    private static IReadOnlyList<Element> Rows(DesktopApp app) =>
        [.. Element.Visible(app.Uia, app.Window).Where(static element => string.Equals(element.AutomationId, Pasted, StringComparison.Ordinal))];

    private static async Task PasteAsync(DesktopApp app, string data, string name, string text, string shown)
    {
        Probe(data, name, text);
        await app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, Pasted, StringComparison.Ordinal) && string.Equals(element.Name, shown, StringComparison.Ordinal)), shown, Ct);
    }

    /// <summary>Hands the probe one paste, written whole before it is named for the probe to take.</summary>
    private static void Probe(string data, string name, string text)
    {
        string folder = Directory.CreateDirectory(Path.Combine(data, "paste-probe")).FullName;
        string part = Path.Combine(folder, name + ".part");
        File.WriteAllText(part, text);
        File.Move(part, Path.Combine(folder, name));
    }

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "polish");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
    }
}
