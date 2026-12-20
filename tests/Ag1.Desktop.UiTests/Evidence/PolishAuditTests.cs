using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;
using static Ag1.Desktop.UiTests.Evidence.PolishCapture;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The craft audit of 2026-12-11 (the owner: "everything to feel like it was built by real craftmanship"): every Settings page and the
/// shell's main states drawn by the real app as the owner, unseen, in the dark theme and the light one, at the smallest window the app
/// allows, its first size and a large one, and at interface sizes of 100, 125 and 150 %. Each capture is kept under
/// <c>artifacts/ui-polish/&lt;page&gt;/</c> as <c>&lt;stage&gt;-&lt;theme&gt;-&lt;size&gt;-&lt;scale&gt;.png</c>, the stage read from
/// <c>AG1_POLISH_STAGE</c> (<c>before</c>, <c>after</c>; <c>shot</c> when unset), beside a text file of every named element's bounds so
/// that edges and gutters can be measured rather than guessed. Settings' pages are fed the scripted data of a debug build's
/// <c>AG1S_DESKTOP_SAMPLES</c>. The captures are <c>PrintWindow</c>'s, from the window's own surface, so no other window or executor's
/// rig shows in them. Nothing here presses a key.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PolishAuditTests
{
    /// <summary>Each Settings page: the row that opens it, its title once it is drawn, and its folder's name.</summary>
    private static readonly (string Entry, string Title, string Page)[] SettingsPages =
    [
        ("settings.section.general", "General", "settings-general"),
        ("settings.section.appearance", "Appearance", "settings-appearance"),
        ("settings.models", "Models", "settings-models"),
        ("settings.topic.local", "Local models", "settings-local-models"),
        ("settings.topic.usage", "Usage and cost", "settings-usage"),
        ("settings.section.access", "Access", "settings-access"),
        ("settings.topic.agents", "Agents", "settings-agents"),
        ("settings.topic.memories", "Memories", "settings-memories"),
        ("settings.topic.skills", "Skills", "settings-skills"),
        ("settings.topic.memory", "Working memory", "settings-memory"),
        ("settings.topic.mcp", "MCP servers", "settings-mcp"),
        ("settings.topic.github", "GitHub", "settings-github"),
        ("settings.topic.web", "Web search", "settings-web"),
        ("settings.section.folders", "Folders and tools", "settings-folders"),
        ("settings.section.keyboard", "Keyboard", "settings-keyboard"),
        ("settings.section.about", "About", "settings-about"),
    ];

    /// <summary>
    /// The themes and interface sizes drawn: dark and light at 100 %, dark at 125 and 150 %; <c>AG1_POLISH_LOOKS=dark</c> draws dark at
    /// 100 % alone, and <c>AG1_POLISH_LOOKS=125</c> or <c>150</c> dark at that size alone.
    /// </summary>
    public static TheoryData<string, int> Looks => Environment.GetEnvironmentVariable("AG1_POLISH_LOOKS") switch
    {
        "dark" => new() { { nameof(ThemeChoice.Graphite), 100 } },
        "125" => new() { { nameof(ThemeChoice.Graphite), 125 } },
        "150" => new() { { nameof(ThemeChoice.Graphite), 150 } },
        _ => new()
        {
            { nameof(ThemeChoice.Graphite), 100 },
            { nameof(ThemeChoice.Light), 100 },
            { nameof(ThemeChoice.Graphite), 125 },
            { nameof(ThemeChoice.Graphite), 150 },
        },
    };

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task Every_Settings_page_at_every_size(string theme, int scale)
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host, theme, scale, samples: true);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        await app.ElementAsync("settings.notifications", Ct);
        IReadOnlyList<(string Name, int Width, int Height)> sizes = Sizes;

        var failures = new List<string>();
        foreach ((string entry, string title, string page) in SettingsPages)
        {
            try
            {
                Resize(app, Sizes[1]);
                await OpenAsync(app, entry);
                // A command posted by Invoke can still be behind the previous page’s last layout pass.
                await WaitForHeadingAsync(app, title);
                await ScrollAsync(app, 0);
                await app.UntilAsync(visible => visible.Any(element => element.AutomationId is "settings.title" && string.Equals(element.Name, title, StringComparison.Ordinal)), title, Ct);
                foreach ((string Name, int Width, int Height) size in sizes)
                {
                    Resize(app, size);
                    await ScrollAsync(app, 0);
                    Keep(app, page, theme, size.Name, scale);
                    failures.AddRange(Squeezed(app, page, size.Name, scale));
                }

                // The rest of a long page, at the first size: its middle and its end.
                Resize(app, Sizes[1]);
                if (await ScrollAsync(app, 50))
                {
                    Keep(app, page, theme, Sizes[1].Name + "-middle", scale);
                    await ScrollAsync(app, 100);
                    Keep(app, page, theme, Sizes[1].Name + "-end", scale);
                }
            }
            catch (Exception failed) when (failed is not OperationCanceledException)
            {
                // One page that cannot be reached leaves the others' pictures standing; the run still fails at its end, with the app's own
                // error log kept beside the pictures, and stops here when the app is gone.
                failures.Add(page + ": " + failed.Message);
                KeepErrors(host, theme, scale);
                if (app.HasExited)
                {
                    failures.Add(page + ": the app ended");
                    break;
                }

                Keep(app, page, theme, "failed", scale);
            }
        }

        try
        {
            if (!app.HasExited)
            {
                await ProviderStatesAsync(app, theme, scale, sizes);
            }
        }
        catch (Exception failed) when (failed is not OperationCanceledException)
        {
            failures.Add("providers: " + failed);
            KeepErrors(host, theme, scale);
            if (!app.HasExited)
            {
                Keep(app, "settings-providers", theme, "failed", scale);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static async Task ProviderStatesAsync(DesktopApp app, string theme, int scale, IReadOnlyList<(string Name, int Width, int Height)> sizes)
    {
        // Models → Providers in each of its states: a key's field open, the other providers and the address form, a refused key.
        Resize(app, Sizes[1]);
        await OpenAsync(app, "settings.models");
        await ScrollAsync(app, 100);
        (await RevealAsync(app, "models.provider.openai.add")).Invoke();
        await RevealAsync(app, "secrets.provider.openai.value");
        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            await ScrollToAsync(app, "secrets.provider.openai.value");
            Keep(app, "settings-providers-add-key", theme, size.Name, scale);
            KeyFieldLinesUp(app, size.Name);
        }

        Resize(app, Sizes[1]);
        (await RevealAsync(app, "secrets.provider.openai.value")).SetValue("bad-sample-key");
        (await RevealAsync(app, "secrets.provider.openai.save")).Invoke();
        await RevealAsync(app, "models.provider.openai.note");
        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            await ScrollToAsync(app, "models.provider.openai.note");
            Keep(app, "settings-providers-refused", theme, size.Name, scale);
        }

        Resize(app, Sizes[1]);
        (await RevealAsync(app, "models.provider.another.open")).Invoke();
        await RevealAsync(app, "models.provider.address.value");
        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            await ScrollToAsync(app, "models.provider.address.value");
            Keep(app, "settings-providers-another", theme, size.Name, scale);
        }

        Resize(app, Sizes[1]);
        (await RevealAsync(app, "models.provider.address.value")).SetValue("http://192.168.1.20:8000/v1");
        (await RevealAsync(app, "models.provider.address.save")).Invoke();
        await RevealAsync(app, "models.provider.address.note");
        await ScrollAsync(app, 100);
        Keep(app, "settings-providers-address-refused", theme, Sizes[1].Name, scale);

        // Two more keys: a page with many providers connected.
        foreach (string provider in new[] { "google", "deepseek" })
        {
            await ScrollAsync(app, 100);
            (await RevealAsync(app, "models.provider." + provider + ".add")).Invoke();
            (await RevealAsync(app, "secrets.provider." + provider + ".value")).SetValue("sample-key");
            (await RevealAsync(app, "secrets.provider." + provider + ".save")).Invoke();
            await app.UntilAsync(visible => !visible.Any(element => string.Equals(element.AutomationId, "models.provider." + provider + ".add", StringComparison.Ordinal)), provider + " connected", Ct);
        }

        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            await ScrollAsync(app, 0);
            Keep(app, "settings-providers-many", theme, size.Name, scale);
        }
    }

    /// <summary>
    /// GitHub, alone, in both its real states: connected with the access table read (the samples), whose page ended the app on
    /// 2026-12-11 when the table was drawn a second time; and not connected (the isolated Host's own answer).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_GitHub_page(bool samples)
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host, nameof(ThemeChoice.Graphite), 100, samples);
        try
        {
            (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
            Resize(app, Sizes[1]);
            (await app.ElementAsync("settings.topic.github", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "settings.title", StringComparison.Ordinal) && string.Equals(element.Name, "GitHub", StringComparison.Ordinal)), "GitHub", Ct);
            Keep(app, samples ? "settings-github" : "settings-github-host", nameof(ThemeChoice.Graphite), Sizes[1].Name, 100);
            Resize(app, Sizes[0]);
            Keep(app, samples ? "settings-github" : "settings-github-host", nameof(ThemeChoice.Graphite), Sizes[0].Name, 100);
            Assert.False(app.HasExited, "The app ended on the GitHub page.");
        }
        finally
        {
            KeepErrors(host, "github-" + (samples ? "samples" : "host"), 100);
        }
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task The_shell_at_every_size(string theme, int scale)
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        IReadOnlyList<(string Name, int Width, int Height)> sizes = scale == 100 ? Sizes : [Sizes[0], Sizes[1]];
        await using (DesktopApp empty = await LaunchAsync(host, theme, scale, samples: false))
        {
            await empty.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "No sessions yet", StringComparison.Ordinal)), "the empty state", Ct);
            foreach ((string Name, int Width, int Height) size in sizes)
            {
                Resize(empty, size);
                Keep(empty, "shell-empty", theme, size.Name, scale);
            }
        }

        string session = await host.CreateSessionInAsync("notes", DesktopHost.Script(
            ModelScript.Call(("t1", "todo", """{"op":"add","text":"Read the notes."}"""), ("t2", "todo", """{"op":"add","text":"Sort them by date."}""")),
            ModelScript.Say("The notes are read; sorting them next.")));
        await host.PromptAsync(session, "Sort the notes by date and put a short summary on top.");
        // Review can start at the complete call. Put the explanation in that same answer so
        // the fixture does not depend on a further model request after the handoff to the user.
        string review = await host.CreateSessionInAsync("notes", DesktopHost.Script(
            [new Ag1.Contracts.Model.TextDelta("Waiting for your review."),
                .. ModelScript.Call(("c1", "complete", """{"summary":"Fixed the error codes.","evidence":[]}"""))]));
        await host.StartGoalAsync(review, "Fix the parser's error codes", planFirst: false);
        await using DesktopApp app = await LaunchAsync(host, theme, scale, samples: false);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "The notes are read; sorting them next.", StringComparison.Ordinal)), "the conversation", Ct);
        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            Keep(app, "shell-session", theme, size.Name, scale);
        }

        Resize(app, Sizes[1]);
        (await app.ElementAsync("details.toggle", Ct)).Invoke();
        await app.ElementAsync("details.environment", Ct);
        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            Keep(app, "shell-session-panel", theme, size.Name, scale);
        }

        Resize(app, Sizes[1]);
        (await app.ElementAsync("details.toggle", Ct)).Invoke();
        (await app.ElementAsync("sidebar.session." + review, Ct)).Select();
        await app.UntilAsync(static visible =>
            visible.Any(static element => string.Equals(element.Name, "Waiting for your review.", StringComparison.Ordinal)) &&
            visible.Any(static element => element.AutomationId is "composer.goal.status"
                && element.Name.Contains("Fix the parser's error codes", StringComparison.Ordinal)
                && element.Name.Contains("Waiting for your review", StringComparison.Ordinal)), "the chosen goal's conversation and review status", Ct);
        Keep(app, "shell-goal", theme, Sizes[1].Name, scale);

        (await app.ElementAsync("session.title", Ct)).Invoke();
        await app.ElementAsync("session.record", Ct);
        Keep(app, "menu-session", theme, Sizes[1].Name, scale);
        (await app.ElementAsync("session.record", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("record.", StringComparison.Ordinal)), "the record page", Ct);
        Keep(app, "record-page", theme, Sizes[1].Name, scale);

        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.ElementAsync("composer.input", Ct);
        (await app.ElementAsync("composer.model", Ct)).Invoke();
        await app.ElementAsync("composer.model.manage", Ct);
        Keep(app, "menu-model", theme, Sizes[1].Name, scale);
        // A flyout's own button does not close it through automation; "Manage models…" does, by opening Settings.
        (await app.ElementAsync("composer.model.manage", Ct)).Invoke();
        await app.ElementAsync("settings.title", Ct);
        (await app.ElementAsync("settings.back", Ct)).Invoke();
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.ElementAsync("composer.input", Ct);

        await AccessMenuAsync(app, theme, scale);

        (await app.ElementAsync("sidebar.search", Ct)).Invoke();
        await app.ElementAsync("palette.search", Ct);
        foreach ((string Name, int Width, int Height) size in sizes)
        {
            Resize(app, size);
            Keep(app, "palette", theme, size.Name, scale);
        }
    }
}
