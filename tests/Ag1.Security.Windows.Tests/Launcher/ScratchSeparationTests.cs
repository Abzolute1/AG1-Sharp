using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Audit 2026-12-02, C2: each container of a session has a scratch directory and a capability of its own, and no tier's
/// profile directories (<c>HOME</c>, <c>USERPROFILE</c>, <c>APPDATA</c>, <c>LOCALAPPDATA</c>, <c>TEMP</c>) are another's. A
/// <c>.gitconfig</c> a read-only command plants in its profile is therefore never the configuration of the next approved
/// write-tier <c>git</c>; nor can one container write into another's scratch directory.
/// </summary>
public sealed class ScratchSeparationTests
{
    // No path below has a space, and cmd takes no quotes inside its command (the launcher quotes each argument whole).

    /// <summary>Plants a file in each profile directory of the container it runs in.</summary>
    private const string Plant =
        "echo [core]> %USERPROFILE%\\.gitconfig& echo x> %HOME%\\.npmrc& echo x> %APPDATA%\\planted& echo x> %LOCALAPPDATA%\\planted& echo x> %TEMP%\\planted& echo PLANTED";

    /// <summary>Says, for each file <see cref="Plant"/> plants, whether the container it runs in finds it.</summary>
    private const string Look =
        "(if exist %USERPROFILE%\\.gitconfig (echo FOUND gitconfig) else (echo ABSENT gitconfig))& (if exist %HOME%\\.npmrc (echo FOUND npmrc) else (echo ABSENT npmrc))"
        + "& (if exist %APPDATA%\\planted (echo FOUND appdata) else (echo ABSENT appdata))& (if exist %LOCALAPPDATA%\\planted (echo FOUND localappdata) else (echo ABSENT localappdata))"
        + "& (if exist %TEMP%\\planted (echo FOUND temp) else (echo ABSENT temp))";

    [Theory]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Tier)]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, ContainmentTier.WriteNet, ContainerRole.Tier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Verifier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.WriteNet, ContainerRole.Tier)]
    public async Task What_one_tier_plants_in_its_profile_is_not_in_the_profile_of_another(
        ContainmentTier planterTier, ContainerRole planterRole, ContainmentTier readerTier, ContainerRole readerRole)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();

        RunResult planted = await fixture.RunAsync(ContainmentFixture.Request(grant, planterTier, session, "cmd.exe", "/d", "/c", Plant) with { Role = planterRole });
        RunResult own = await fixture.RunAsync(ContainmentFixture.Request(grant, planterTier, session, "cmd.exe", "/d", "/c", Look) with { Role = planterRole });
        RunResult other = await fixture.RunAsync(ContainmentFixture.Request(grant, readerTier, session, "cmd.exe", "/d", "/c", Look) with { Role = readerRole });

        // Positive control: the planter finds all five in its own profile.
        Assert.True(planted.Output.Contains("PLANTED", StringComparison.Ordinal), planted.Output + planted.Error);
        Assert.Equal(5, own.Lines.Count(static line => line.StartsWith("FOUND ", StringComparison.Ordinal)));
        Assert.True(other.Exit.ExitCode == 0, other.Error);
        Assert.Equal(["ABSENT gitconfig", "ABSENT npmrc", "ABSENT appdata", "ABSENT localappdata", "ABSENT temp"], other.Lines.Select(static line => line.Trim()), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Tier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.ReadOnly, ContainerRole.Tier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Verifier)]
    [InlineData(ContainmentTier.WriteNet, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Tier)]
    public async Task No_container_can_write_or_read_the_scratch_directory_of_another(
        ContainmentTier writerTier, ContainerRole writerRole, ContainmentTier ownerTier, ContainerRole ownerRole)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();
        string owned = Path.Combine(fixture.Options.DataRoot, "sessions", session.ToString(), SessionScratch.DirectoryName(ownerTier, ownerRole));

        RunResult made = await fixture.RunAsync(ContainmentFixture.Request(grant, ownerTier, session, "cmd.exe", "/d", "/c", "echo own> %USERPROFILE%\\own.txt") with { Role = ownerRole });
        RunResult written = await fixture.RunAsync(ContainmentFixture.Request(grant, writerTier, session, "cmd.exe", "/d", "/c", $"echo [core]> {owned}\\profile\\.gitconfig") with { Role = writerRole });
        RunResult read = await fixture.RunAsync(ContainmentFixture.Request(grant, writerTier, session, "cmd.exe", "/d", "/c", $"type {owned}\\profile\\own.txt") with { Role = writerRole });

        Assert.True(made.Exit.ExitCode == 0 && File.Exists(Path.Combine(owned, "profile", "own.txt")), made.Error);
        Assert.NotEqual(0, written.Exit.ExitCode);
        Assert.Contains("denied", written.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(owned, "profile", ".gitconfig")));
        Assert.NotEqual(0, read.Exit.ExitCode);
        Assert.DoesNotContain("own", read.Output, StringComparison.Ordinal);
    }
}
