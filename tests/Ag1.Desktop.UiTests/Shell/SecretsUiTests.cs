using System.Runtime.InteropServices;
using System.Text;
using Ag1.Desktop.UiTests.Support;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// A provider's key in Settings, Models, under UI Automation against a real Host (P6.4 contract 5, AC-6.05's page; plan revision 90,
/// C35; v11, stage D): a pasted key, spaces around it, opened in place with Add key, is saved once approved in the approval sheet,
/// which shows its fingerprint and never the key; the row then shows only "Connected" and the models, the Host keeping the key's
/// fingerprint; nothing in the window and no file the Host or the desktop wrote holds the key; and Remove takes it out of the vault.
/// The app is the owner, unseen (<see cref="OwnerApp"/>), and the key is put in its box through UI Automation's Value pattern: no key
/// is pressed.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SecretsUiTests
{
    private const string Canary = "canary-c35-ui-5d1a-0123456789abcdef";
    private const string Row = "models.provider.anthropic";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pasted_key_is_saved_shown_only_as_connected_held_nowhere_and_removed()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using (DesktopApp app = await OwnerApp.LaunchAsync(host, Ct))
        {
            (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
            (await app.ElementAsync("settings.models", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => IsRow(element, "Anthropic, no key")), "the key not set", Ct);

            (await app.ElementAsync(Row + ".add", Ct)).Invoke();
            Type(await app.ElementAsync("secrets.provider.anthropic.value", Ct), "  " + Canary + " ");
            (await app.ElementAsync("secrets.provider.anthropic.save", Ct)).Invoke();

            // A Host before the provider setup asks in the approval sheet (SI-11), whose fields name the key and its fingerprint, never the
            // key; since it, the owner typing the key into the owner's own window is the authorisation (provider.key.set).
            try
            {
                await ApproveIfAskedAsync(app, Canary, "Anthropic, Connected");
            }
            catch (TimeoutException failure)
            {
                bool saved = (await host.SecretStatusAsync("provider", "anthropic")).Present;
                IReadOnlyList<Element> rows = Element.Visible(app.Uia, app.Window);
                bool problem = rows.Any(static item => IsRow(item, "Anthropic, Key not accepted"));
                bool editor = rows.Any(static item => item.AutomationId is "secrets.provider.anthropic.value");
                bool refused = rows.Any(static item => item.Name.StartsWith("Not saved", StringComparison.Ordinal));
                bool empty = rows.Any(static item => item.Name.StartsWith("Paste a key", StringComparison.Ordinal));
                bool replace = rows.Any(static item => item.AutomationId is Row + ".group.replace");
                IUIAutomationElementArray matches = app.Window.FindAll(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, Row + ".group"));
                bool hidden = matches.Length > 0 && matches.GetElement(0).CurrentIsOffscreen;
                throw new TimeoutException($"Provider state saved={saved} refused={refused} empty={empty} problem={problem} editor={editor} replace={replace} groups={matches.Length} offscreen={hidden}.", failure);
            }
            Ag1.Contracts.Ipc.SecretStatusBody status = await host.SecretStatusAsync("provider", "anthropic");
            Assert.True(status.Present);
            Assert.Matches("^[0-9a-f]{8}$", status.Fingerprint8);
            Assert.DoesNotContain(Texts(app), static text => text.Contains(Canary, StringComparison.Ordinal));
            Assert.Null(Element.Find(app.Uia, app.Window, "secrets.provider.anthropic.value"));

            // A replacement never survives leaving Models. The saved key must still
            // be manageable when the independent provider and model reads finish again.
            (await app.ElementAsync(Row + ".group.replace", Ct)).Invoke();
            Type(await app.ElementAsync(Row + ".group.value", Ct), "discard-" + Canary);
            (await app.ElementAsync("settings.section.general", Ct)).Invoke();
            await app.ElementAsync("settings.notifications", Ct);
            (await app.ElementAsync("settings.models", Ct)).Invoke();
            await app.ElementAsync(Row + ".group.replace", Ct);
            Assert.Null(Element.Find(app.Uia, app.Window, Row + ".group.value"));
            Assert.Equal(status.Fingerprint8, (await host.SecretStatusAsync("provider", "anthropic")).Fingerprint8);

            (await app.ElementAsync(Row + ".group.remove", Ct)).Invoke();
            await ApproveIfAskedAsync(app, Canary, "Anthropic, no key");
            Assert.False((await host.SecretStatusAsync("provider", "anthropic")).Present);
        }

        await host.StopAsync();
        byte[] canary = Encoding.UTF8.GetBytes(Canary);
        byte[] wide = Encoding.Unicode.GetBytes(Canary);
        Assert.All(
            Directory.GetFiles(host.Options.DataDirectory, "*", SearchOption.AllDirectories),
            file =>
            {
                byte[] bytes = File.ReadAllBytes(file);
                Assert.True(bytes.AsSpan().IndexOf(canary) < 0 && bytes.AsSpan().IndexOf(wide) < 0, $"{file} holds the key");
            });
    }

    /// <summary>
    /// Waits for the row to read <paramref name="state"/>, approving the sheet first when the Host asks, once its request is read whole and
    /// after checking that no text in the window holds <paramref name="secret"/>.
    /// </summary>
    private static async Task ApproveIfAskedAsync(DesktopApp app, string secret, string state)
    {
        IReadOnlyList<Element> seen = await app.UntilAsync(visible => visible.Any(static element => element is { AutomationId: "approval.approve", Enabled: true }) || visible.Any(element => IsRow(element, state)), "the sheet or the row's new state", Ct);
        if (seen.FirstOrDefault(static element => element is { AutomationId: "approval.approve", Enabled: true }) is not { } approve)
        {
            Assert.DoesNotContain(Texts(app), text => text.Contains(secret, StringComparison.Ordinal));
            return;
        }

        Assert.Contains(Texts(app), static text => text.StartsWith("Fingerprint", StringComparison.Ordinal));
        Assert.DoesNotContain(Texts(app), text => text.Contains(secret, StringComparison.Ordinal));
        approve.Invoke();
        await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.deny") is null ? app.Window : null, TimeSpan.FromSeconds(30), "the sheet closed", Ct);
        await app.UntilAsync(visible => visible.Any(element => IsRow(element, state)), state, Ct);
    }

    /// <summary>Whether <paramref name="element"/> is Anthropic's row, its name starting with <paramref name="start"/>.</summary>
    private static bool IsRow(Element element, string start) =>
        (string.Equals(element.AutomationId, Row, StringComparison.Ordinal)
            || string.Equals(element.AutomationId, Row + ".group", StringComparison.Ordinal))
        && element.Name.StartsWith(start, StringComparison.Ordinal);

    /// <summary>Every name and value in the window, on screen or scrolled out of it.</summary>
    private static List<string> Texts(DesktopApp app)
    {
        IUIAutomationElementArray all = app.Window.FindAll(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreateTrueCondition());
        var texts = new List<string>();
        for (int index = 0; index < all.Length; index++)
        {
            IUIAutomationElement element = all.GetElement(index);
            texts.Add(Element.Text(element.CurrentName));
            if (element.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId) is IUIAutomationValuePattern value && !element.CurrentIsPassword)
            {
                texts.Add(Element.Text(value.CurrentValue));
            }
        }

        return texts;
    }

    /// <summary>Puts <paramref name="text"/> in a box through its value pattern, as a paste would.</summary>
    private static unsafe void Type(Element box, string text)
    {
        nint value = Marshal.StringToBSTR(text);
        try
        {
            ((IUIAutomationValuePattern)box.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId)).SetValue(new Windows.Win32.Foundation.BSTR((char*)value));
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }
}
