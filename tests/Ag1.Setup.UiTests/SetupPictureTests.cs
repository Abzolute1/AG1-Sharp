using System.Globalization;
using Ag1.Setup.UiTests.Support;

namespace Ag1.Setup.UiTests;

/// <summary>
/// Every state of the setup window, drawn by the real program in a sandbox and kept as pictures in <c>artifacts/installer/&lt;theme&gt;-&lt;scale&gt;</c>,
/// dark first, then light, each at 100 % and 150 %. Each run is driven through UI Automation only, and each checks what the sandbox
/// holds afterwards: installed, nothing left after a cancel or a failed first copy, everything but the shortcut when only it failed.
/// </summary>
[Collection(SetupRig.Name)]
public sealed class SetupPictureTests
{
    private const string Install = "Install AG1 Sharp";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, double> Looks() => new()
    {
        { "dark", 1 },
        { "dark", 1.5 },
        { "light", 1 },
        { "light", 1.5 },
    };

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task The_welcome_the_install_under_way_and_done_are_pictured(string theme, double scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-install");
        using (var go = Go(out string name))
        {
            await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", name)), Ct);
            await setup.PageAsync(Install, Ct);
            setup.Keep(look.Picture("01-welcome"));
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.step.CopyFiles.detail", static words => words.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            setup.Keep(look.Picture("02-installing"));
            go.Set();
            await setup.PageAsync("AG1 Sharp is installed", Ct);
            setup.Keep(look.Picture("03-done"));
        }

        Assert.True(File.Exists(Path.Combine(sandbox.InstallDirectory, "ag1s-desktop.exe")));
        Assert.EndsWith(sandbox.InstallDirectory, await File.ReadAllTextAsync(sandbox.PathFile, Ct), StringComparison.Ordinal);
        Assert.True(File.Exists(sandbox.EntryFile));
        Assert.True(File.Exists(sandbox.Shortcut));
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task A_cancel_during_a_first_copy_is_pictured_and_leaves_nothing(string theme, double scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-cancel");
        using (var go = Go(out string name))
        {
            await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", name)), Ct);
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.step.CopyFiles.detail", static words => words.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            (await setup.ElementAsync("setup.cancel", Ct)).Invoke();
            await setup.NamedAsync("setup.cancel", static words => words.StartsWith("Cancelling", StringComparison.Ordinal), Ct);
            go.Set();
            await setup.PageAsync("Setup was cancelled", Ct);
            setup.Keep(look.Picture("04-cancelled"));
        }

        AssertNothingInstalled(sandbox);
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task Each_failure_is_pictured_and_leaves_what_it_says(string theme, double scale)
    {
        var look = new Look(theme, scale);

        // A file in use part of the way through a first copy: the copy is removed again.
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-fail-copy");
        await Fail(sandbox, look, "05-failed-copy", ("FAIL", "copy"));
        AssertNothingInstalled(sandbox);

        // A release that does not match its manifest: nothing is written.
        sandbox = RigSandbox.Create(look.Name + "-fail-verify");
        sandbox.Tamper();
        await Fail(sandbox, look, "06-failed-verify");
        AssertNothingInstalled(sandbox);

        // The desktop could not make its shortcut: everything else is installed.
        sandbox = RigSandbox.Create(look.Name + "-fail-shortcut");
        await Fail(sandbox, look, "07-failed-shortcut", ("FAIL", "shortcut"));
        Assert.True(File.Exists(sandbox.EntryFile));
        Assert.False(File.Exists(sandbox.Shortcut));

        // A reason of six hundred characters: it scrolls in its own box, nothing of it cut off.
        sandbox = RigSandbox.Create(look.Name + "-fail-long");
        await Fail(sandbox, look, "14-failed-long", ("FAIL", "long"));
        AssertNothingInstalled(sandbox);
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task An_update_is_pictured_cancellable_during_its_copy_and_finishes_whole(string theme, double scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-update");
        sandbox.InstallEarlier();
        using (var go = Go(out string name))
        {
            await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", name)), Ct);
            await setup.PageAsync("Update AG1 Sharp", Ct);
            setup.Keep(look.Picture("08-welcome-update"));
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.step.CopyFiles.detail", static words => words.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            Assert.True((await setup.ElementAsync("setup.cancel", Ct)).Enabled);
            setup.Keep(look.Picture("09-updating"));
            go.Set();
            await setup.PageAsync("AG1 Sharp is up to date", Ct);
            setup.Keep(look.Picture("10-updated"));
        }

        Assert.False(File.Exists(Path.Combine(sandbox.InstallDirectory, "old-only.dll")));
        Assert.False(Directory.Exists(sandbox.InstallDirectory + ".setup-old.ag1s"));
        Assert.False(Directory.Exists(sandbox.InstallDirectory + ".setup-staging.ag1s"));
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task A_cancel_during_an_update_copy_is_pictured_and_leaves_the_earlier_version(string theme, double scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-update-cancel");
        sandbox.InstallEarlier();
        using (var go = Go(out string name))
        {
            await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", name)), Ct);
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.step.CopyFiles.detail", static words => words.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            (await setup.ElementAsync("setup.cancel", Ct)).Invoke();
            await setup.NamedAsync("setup.cancel", static words => words.StartsWith("Cancelling", StringComparison.Ordinal), Ct);
            go.Set();
            await setup.PageAsync("Setup was cancelled", Ct);
            setup.Keep(look.Picture("12-update-cancelled"));
        }

        Assert.Equal("client, earlier", await File.ReadAllTextAsync(Path.Combine(sandbox.InstallDirectory, "ag1s.exe"), Ct));
        Assert.True(File.Exists(Path.Combine(sandbox.InstallDirectory, "old-only.dll")));
        Assert.False(Directory.Exists(sandbox.InstallDirectory + ".setup-staging.ag1s"));
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task A_program_running_from_the_installation_holds_the_welcome_until_Try_again_finds_it_closed(string theme, double scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-running");
        sandbox.InstallEarlier();
        sandbox.Running("ag1s-host.exe (process 4120)", "ag1s-desktop.exe (process 5532)");
        await using (SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(), Ct))
        {
            await setup.NamedAsync("setup.running", static words => words.Contains("ag1s-host.exe (process 4120)", StringComparison.Ordinal), Ct);
            await setup.NamedAsync("setup.primary", static words => string.Equals(words, "Try again", StringComparison.Ordinal), Ct);
            setup.Keep(look.Picture("13-welcome-running"));

            // Still running: Try again finds it so. Closed: the welcome offers the update.
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.primary", static words => string.Equals(words, "Try again", StringComparison.Ordinal), Ct);
            sandbox.Running();
            (await setup.ElementAsync("setup.primary", Ct)).Invoke();
            await setup.NamedAsync("setup.primary", static words => string.Equals(words, "Update", StringComparison.Ordinal), Ct);
        }

        Assert.Equal("client, earlier", await File.ReadAllTextAsync(Path.Combine(sandbox.InstallDirectory, "ag1s.exe"), Ct));
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task An_older_Windows_is_pictured_on_the_welcome_with_Install_disabled(string theme, double scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.Create(look.Name + "-blocked");
        await using (SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(("FAIL", "windows")), Ct))
        {
            await setup.ElementAsync("setup.blocker", Ct);
            Assert.False((await setup.ElementAsync("setup.primary", Ct)).Enabled);
            setup.Keep(look.Picture("11-welcome-blocked"));
        }

        AssertNothingInstalled(sandbox);
    }

    [Fact]
    public async Task Each_art_candidate_is_pictured_in_the_window_dark_and_light()
    {
        foreach (string art in new[] { "Lattice", "Contours", "Threads", "Ridges" })
        {
            foreach (string theme in new[] { "dark", "light" })
            {
                RigSandbox sandbox = RigSandbox.Create("art-" + art + "-" + theme);
                await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, new Dictionary<string, string>(StringComparer.Ordinal) { ["THEME"] = theme, ["ART"] = art }, Ct);
                await setup.PageAsync(Install, Ct);
                setup.Keep(Path.Combine(RigSandbox.Pictures, "art", art.ToLowerInvariant() + "-" + theme + ".png"));
            }
        }
    }

    private static async Task Fail(RigSandbox sandbox, Look look, string picture, params (string Name, string Value)[] settings)
    {
        await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(settings), Ct);
        (await setup.ElementAsync("setup.primary", Ct)).Invoke();
        await setup.PageAsync("Setup could not finish", Ct);
        setup.Keep(look.Picture(picture));
    }

    private static void AssertNothingInstalled(RigSandbox sandbox)
    {
        Assert.False(Directory.Exists(sandbox.InstallDirectory), "The installation's folder is left.");
        Assert.False(Directory.Exists(sandbox.InstallDirectory + ".setup-staging.ag1s"), "The staging folder is left.");
        Assert.False(File.Exists(sandbox.PathFile), "The PATH was written.");
        Assert.False(File.Exists(sandbox.EntryFile), "The uninstall entry was written.");
        Assert.False(File.Exists(sandbox.Shortcut), "The shortcut was made.");
    }

    private static int _goes;

    /// <summary>The event a held install waits on, by a name no other run uses.</summary>
    private static EventWaitHandle Go(out string name)
    {
        name = string.Create(CultureInfo.InvariantCulture, $"AG1-SetupRig-{Environment.ProcessId}-{Interlocked.Increment(ref _goes)}");
        return new EventWaitHandle(initialState: false, EventResetMode.ManualReset, name);
    }
}
