using Ag1.Cli.Setup;
using Ag1.Cli.Tests.Support;
using Ag1.Setup.Tests.Support;

namespace Ag1.Setup.Tests;

/// <summary>
/// The setup window's state over <c>ag1s setup install</c>'s own code, on the setup tests' fake machine: each step as it ends, a failure
/// at each real step with its reason, what was changed and what to do, and a cancel at each point with what it leaves on the machine.
/// </summary>
public sealed class SetupWindowModelTests : IDisposable
{
    private const string Version = "0.1.0";

    private static readonly Dictionary<string, string> Full = new(StringComparer.Ordinal)
    {
        ["ag1s.exe"] = "client",
        ["ag1s-host.exe"] = "host",
        ["ag1s-desktop.exe"] = "desktop",
        ["contained/ag1s-toolhost.exe"] = "toolhost",
        ["contained/ag1s-probe.exe"] = "probe",
        ["Assets/AppIcon.ico"] = "icon",
        ["Guide/user-guide.md"] = "# guide",
    };

    private readonly FakeSetupMachine _fake = new();
    private readonly StepMachine _machine;

    public SetupWindowModelTests()
    {
        _machine = new StepMachine(_fake);
        _fake.Release(Full);
    }

    private SetupLayout Layout => SetupLayout.For(_fake);

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task A_first_install_shows_each_step_done_and_lists_what_it_changed()
    {
        SetupWindowModel model = Model();
        Assert.Equal(SetupPage.Welcome, model.Page);
        Assert.Equal("Install AG1 Sharp", model.Heading);
        Assert.True(model.CanInstall);
        Assert.All(model.Steps, static row => Assert.Equal(StepState.Waiting, row.State));

        await model.InstallAsync();

        Assert.Equal(SetupPage.Done, model.Page);
        Assert.Equal("AG1 Sharp is installed", model.Heading);
        Assert.All(model.Steps, static row => Assert.Equal(StepState.Done, row.State));
        Assert.Equal("8 files copied and checked", Row(model, SetupStep.CopyFiles).Detail);
        Assert.True(model.PathAdded);
        Assert.Equal(5, model.Changes.Count);
        Assert.Equal("Put the program in its folder, AG1Sharp (8 files)", model.Changes[0]);
        Assert.False(Directory.Exists(Layout.StagingDirectory));
        Assert.False(Directory.Exists(Layout.OldDirectory));
        Assert.True(File.Exists(Path.Combine(Layout.InstallDirectory, "ag1s-desktop.exe")));
        Assert.True(File.Exists(Layout.ShortcutPath));
        Assert.EndsWith(Layout.InstallDirectory, _fake.UserPath, StringComparison.Ordinal);
        Assert.NotNull(_fake.Entry);
        Assert.False(model.Cancel());
    }

    [Fact]
    public async Task An_update_says_so_and_marks_what_was_already_in_place()
    {
        await Model().InstallAsync();
        await File.WriteAllTextAsync(Path.Combine(Layout.InstallDirectory, "left-by-earlier.dll"), "old", TestContext.Current.CancellationToken);

        SetupWindowModel model = Model();
        Assert.True(model.Facts.Existing);
        Assert.Equal("Update AG1 Sharp", model.Heading);
        await model.InstallAsync();

        Assert.Equal("AG1 Sharp is up to date", model.Heading);
        Assert.Equal(StepState.Unchanged, Row(model, SetupStep.AddToPath).State);
        Assert.Equal("Already on your PATH", Row(model, SetupStep.AddToPath).Detail);
        Assert.False(model.PathAdded);
        Assert.Contains(model.Changes, static change => change.StartsWith("Replaced the program in ", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(Layout.InstallDirectory, "left-by-earlier.dll")));
    }

    [Fact]
    public async Task A_release_without_the_desktop_or_contained_tools_skips_those_steps()
    {
        using var bare = new FakeSetupMachine();
        bare.Release(new Dictionary<string, string>(StringComparer.Ordinal) { ["ag1s.exe"] = "client", ["ag1s-host.exe"] = "host" });
        SetupWindowModel model = Model(bare);

        await model.InstallAsync();

        Assert.Equal(SetupPage.Done, model.Page);
        Assert.Equal(StepState.Skipped, Row(model, SetupStep.AllowContained).State);
        Assert.Equal(StepState.Unchanged, Row(model, SetupStep.CreateShortcut).State);
        Assert.Equal("Not needed: this release has no desktop", Row(model, SetupStep.CreateShortcut).Detail);
        Assert.Empty(bare.Contained);
    }

    [Fact]
    public async Task An_older_Windows_blocks_the_install_on_the_welcome()
    {
        _fake.OsBuild = 22621;
        SetupWindowModel model = Model();

        Assert.Equal("AG1 Sharp needs Windows 11 version 23H2 (build 22631) or later. This PC has build 22621.", model.Facts.Blocker);
        Assert.False(model.CanInstall);
        await model.InstallAsync();

        Assert.Equal(SetupPage.Welcome, model.Page);
        AssertNothingInstalled();
    }

    [Fact]
    public void Too_little_room_or_running_from_the_installation_blocks_the_install()
    {
        SetupFacts full = SetupFacts.Read(_machine, Version, static _ => 10);
        Assert.StartsWith("There is not enough room on ", full.Blocker, StringComparison.Ordinal);

        Directory.CreateDirectory(Layout.InstallDirectory);
        _fake.PayloadDirectory = Layout.InstallDirectory;
        SetupFacts itself = SetupFacts.Read(_machine, Version, static _ => null);
        Assert.Equal("This is the installed copy of AG1 Sharp. Run setup from the folder you extracted the release to.", itself.Blocker);
    }

    [Fact]
    public async Task A_release_that_does_not_match_its_manifest_fails_at_verify_and_changes_nothing()
    {
        await File.WriteAllTextAsync(Path.Combine(_fake.PayloadDirectory, "planted.dll"), "not in the manifest", TestContext.Current.CancellationToken);
        SetupWindowModel model = Model();

        await model.InstallAsync();

        Assert.Equal(SetupPage.Failed, model.Page);
        Assert.Equal(SetupStep.VerifyPayload, model.FailedStep);
        Assert.StartsWith("The payload does not match its manifest", model.Reason, StringComparison.Ordinal);
        Assert.Contains("planted.dll", model.Reason, StringComparison.Ordinal);
        Assert.Empty(model.Changes);
        Assert.StartsWith("The release is damaged", model.Advice, StringComparison.Ordinal);
        Assert.Equal(StepState.Done, Row(model, SetupStep.CheckWindows).State);
        Assert.Equal(StepState.Failed, Row(model, SetupStep.VerifyPayload).State);
        Assert.All(model.Steps.Skip(2), static row => Assert.Equal(StepState.Skipped, row.State));
        AssertNothingInstalled();
        Assert.True(model.CanInstall);
    }

    [Fact]
    public async Task A_file_in_use_during_a_first_copy_fails_and_removes_what_was_copied()
    {
        List<FileStream> locks = [];
        try
        {
            SetupWindowModel model = Model(new Paced.Hook(SetupStep.CopyFiles, 2, () => locks.AddRange(LockRelease())));

            await model.InstallAsync();

            Assert.Equal(SetupPage.Failed, model.Page);
            Assert.Equal(SetupStep.CopyFiles, model.FailedStep);
            Assert.Contains("being used by another process", model.Reason, StringComparison.Ordinal);
            Assert.Equal("Stopped; the new files were removed", Row(model, SetupStep.CopyFiles).Detail);
            Assert.True(model.CopyRemoved);
            Assert.Empty(model.Changes);
            Assert.Equal("Close any program that may be using the release's files, then try again.", model.Advice);
            AssertNothingInstalled();
        }
        finally
        {
            locks.ForEach(static stream => stream.Dispose());
        }
    }

    [Fact]
    public async Task A_file_in_use_during_an_update_copy_fails_and_leaves_the_earlier_version_whole()
    {
        await Model().InstallAsync();
        List<FileStream> locks = [];
        try
        {
            SetupWindowModel model = Model(new Paced.Hook(SetupStep.CopyFiles, 2, () => locks.AddRange(LockRelease())));

            await model.InstallAsync();

            Assert.Equal(SetupStep.CopyFiles, model.FailedStep);
            Assert.Empty(model.Changes);
            Assert.StartsWith("The installed version was not touched.", model.Advice, StringComparison.Ordinal);
            Assert.Empty(PayloadManifest.Verify(Layout.InstallDirectory).Problems);
            Assert.False(Directory.Exists(Layout.StagingDirectory));
        }
        finally
        {
            locks.ForEach(static stream => stream.Dispose());
        }
    }

    [Theory]
    [InlineData(nameof(SetupStep.AddToPath), 2)]
    [InlineData(nameof(SetupStep.RegisterApp), 3)]
    public async Task A_refused_write_after_the_swap_leaves_the_program_whole_and_names_the_one_item_missing(string name, int changes)
    {
        SetupStep step = Enum.Parse<SetupStep>(name);
        _machine.Refuse = step;
        SetupWindowModel model = Model();

        await model.InstallAsync();

        Assert.Equal(SetupPage.Failed, model.Page);
        Assert.Equal(step, model.FailedStep);
        Assert.Contains("is denied", model.Reason, StringComparison.Ordinal);
        Assert.Equal(changes, model.Changes.Count);
        Assert.StartsWith("Put the program in its folder", model.Changes[0], StringComparison.Ordinal);
        Assert.StartsWith("AG1 Sharp itself is installed and whole; only ", model.Advice, StringComparison.Ordinal);
        Assert.EndsWith("Running setup again adds it.", model.Advice, StringComparison.Ordinal);
        Assert.Empty(PayloadManifest.Verify(Layout.InstallDirectory).Problems);
        Assert.Equal(StepState.Failed, Row(model, step).State);
        Assert.Equal(StepState.Skipped, Row(model, SetupStep.CreateShortcut).State);
    }

    [Fact]
    public async Task A_shortcut_the_desktop_did_not_make_fails_with_everything_else_installed_and_a_retry_finishes_it()
    {
        _fake.ShortcutExitCode = 1;
        SetupWindowModel model = Model();

        await model.InstallAsync();

        Assert.Equal(SetupStep.CreateShortcut, model.FailedStep);
        Assert.Equal("The desktop did not create its Start-menu shortcut (exit 1); everything else is installed.", model.Reason);
        Assert.Equal(4, model.Changes.Count);
        Assert.StartsWith("AG1 Sharp itself is installed and whole; only its Start menu shortcut is missing.", model.Advice, StringComparison.Ordinal);
        Assert.NotNull(_fake.Entry);
        Assert.False(File.Exists(Layout.ShortcutPath));

        _fake.ShortcutExitCode = 0;
        await model.InstallAsync();

        Assert.Equal(SetupPage.Done, model.Page);
        Assert.Null(model.FailedStep);
        Assert.True(File.Exists(Layout.ShortcutPath));
    }

    [Fact]
    public async Task A_cancel_before_the_copy_stops_with_nothing_changed()
    {
        SetupWindowModel? model = null;
        model = Model(new Paced.Hook(SetupStep.VerifyPayload, 0, () => Assert.True(model!.Cancel())));

        await model.InstallAsync();

        Assert.Equal(SetupPage.Cancelled, model.Page);
        Assert.Equal("Setup was cancelled", model.Heading);
        Assert.Empty(model.Changes);
        Assert.Equal("Run setup again whenever you like.", model.Advice);
        Assert.Equal(StepState.Skipped, Row(model, SetupStep.CopyFiles).State);
        Assert.False(model.CopyRemoved);
        AssertNothingInstalled();
    }

    [Fact]
    public async Task A_cancel_during_a_first_copy_removes_the_copied_files_and_changes_nothing_else()
    {
        SetupWindowModel? model = null;
        model = Model(new Paced.Hook(SetupStep.CopyFiles, 3, () => Assert.True(model!.Cancel())));

        await model.InstallAsync();

        Assert.Equal(SetupPage.Cancelled, model.Page);
        Assert.Equal(StepState.Removed, Row(model, SetupStep.CopyFiles).State);
        Assert.Equal("The new files were removed", Row(model, SetupStep.CopyFiles).Detail);
        Assert.True(model.CopyRemoved);
        Assert.Empty(model.Changes);
        Assert.False(model.Cancelling);
        AssertNothingInstalled();
    }

    [Fact]
    public async Task A_cancel_during_an_update_copy_stops_it_and_leaves_the_earlier_version_whole()
    {
        await Model().InstallAsync();
        SetupWindowModel? model = null;
        await File.WriteAllTextAsync(Path.Combine(_fake.PayloadDirectory, "ag1s.exe"), "client, the next version", TestContext.Current.CancellationToken);
        _fake.Release(new Dictionary<string, string>(Full, StringComparer.Ordinal) { ["ag1s.exe"] = "client, the next version" });
        model = Model(new Paced.Hook(SetupStep.CopyFiles, 3, () =>
        {
            Assert.True(model!.CanCancel);
            Assert.True(model.Cancel());
        }));

        await model.InstallAsync();

        Assert.Equal(SetupPage.Cancelled, model.Page);
        Assert.True(model.CopyRemoved);
        Assert.Empty(model.Changes);
        Assert.Equal("client", await File.ReadAllTextAsync(Path.Combine(Layout.InstallDirectory, "ag1s.exe"), TestContext.Current.CancellationToken));
        Assert.Empty(PayloadManifest.Verify(Layout.InstallDirectory).Problems);
        Assert.False(Directory.Exists(Layout.StagingDirectory));
    }

    [Fact]
    public async Task A_cancel_once_the_files_are_in_place_lets_the_install_finish()
    {
        SetupWindowModel? model = null;
        model = Model(new Paced.Hook(SetupStep.AddToPath, 0, () => Assert.True(model!.Cancel())));

        await model.InstallAsync();

        Assert.Equal(SetupPage.Done, model.Page);
        Assert.False(model.Cancelling);
        Assert.NotNull(_fake.Entry);
        Assert.True(File.Exists(Layout.ShortcutPath));
    }

    [Fact]
    public async Task A_refused_access_entry_on_the_staged_copy_changes_nothing()
    {
        _machine.Refuse = SetupStep.AllowContained;
        SetupWindowModel model = Model();

        await model.InstallAsync();

        Assert.Equal(SetupStep.AllowContained, model.FailedStep);
        Assert.Empty(model.Changes);
        Assert.True(model.CopyRemoved);
        AssertNothingInstalled();
    }

    [Fact]
    public async Task A_program_running_from_the_installation_holds_the_welcome_until_it_is_closed()
    {
        await Model().InstallAsync();
        _fake.Running.Add("ag1s-host.exe (process 4242)");
        SetupWindowModel model = Model();

        Assert.Equal("ag1s-host.exe (process 4242)", Assert.Single(model.Facts.Running));
        Assert.False(model.CanInstall);
        await model.InstallAsync();
        Assert.Equal(SetupPage.Welcome, model.Page);

        _fake.Running.Clear();
        model.Recheck();

        Assert.Empty(model.Facts.Running);
        Assert.True(model.CanInstall);
    }

    private SetupWindowModel Model(Paced.Hook? hook = null) => Model(_machine, hook);

    private static SetupWindowModel Model(ISetupMachine machine, Paced.Hook? hook = null) =>
        new(machine, SetupFacts.Read(machine, Version, static _ => 64L << 30), static update => update(), hook is null ? null : inner => new Paced(inner, hook), () => SetupFacts.Read(machine, Version, static _ => 64L << 30));

    private static StepRow Row(SetupWindowModel model, SetupStep step) => model.Steps.Single(row => row.Step == step);

    /// <summary>Opens every file of the release for this test alone, as a running program would hold them.</summary>
    private List<FileStream> LockRelease() =>
    [
        .. Directory.EnumerateFiles(_fake.PayloadDirectory, "*", SearchOption.AllDirectories)
            .Select(static file => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)),
    ];

    private void AssertNothingInstalled()
    {
        Assert.False(Directory.Exists(Layout.InstallDirectory), "The installation's folder is left.");
        Assert.False(Directory.Exists(Layout.StagingDirectory), "The staging folder is left.");
        Assert.False(Directory.Exists(Layout.OldDirectory), "An old folder is left.");
        Assert.Equal(@"C:\Tools;%USERPROFILE%\bin", _fake.UserPath);
        Assert.Null(_fake.Entry);
        Assert.False(File.Exists(Layout.ShortcutPath));
        Assert.Empty(_fake.Contained);
    }
}
