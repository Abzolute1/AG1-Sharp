using Ag1.Domain.Containment;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Tests.Profiles;

/// <summary>
/// Windows' table of the AppContainers that ran in this sign-in, read without starting one (2026-12-03): the reading the launcher
/// tells a full table by, and the count <c>host.status</c> reports.
/// </summary>
public sealed class AppContainerTableTests
{
    /// <summary>A container no process ever ran in: its stem is all zeros, which neither the product nor the tests' pools hand out.</summary>
    private static readonly string NeverRun = CapabilityNames.ContainerProfile(CapabilityNames.ContainerStem(0), ContainmentTier.ReadOnly, ContainerRole.Tier);

    [Fact]
    public void The_table_of_this_sign_in_is_read_and_every_entry_is_an_app_container()
    {
        IReadOnlySet<string>? entries = AppContainerTable.Entries();

        // Windows' own packaged apps (the Start menu, the shell) run in containers, so a signed-in session always has some.
        Assert.NotNull(entries);
        Assert.NotEmpty(entries);
        Assert.All(entries, static sid => Assert.StartsWith("S-1-15-2-", sid, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(true, AppContainerTable.HasEntry(entries.First()));
        Assert.StartsWith(@"\Sessions\", AppContainerTable.DirectoryPath, StringComparison.Ordinal);
    }

    [Fact]
    public void A_container_that_never_ran_has_no_entry_and_is_not_counted_as_the_products()
    {
        string sid = AppContainerProfile.SidOf(NeverRun);

        Assert.Equal(false, AppContainerTable.HasEntry(sid));
        SandboxTableReading? reading = AppContainerTable.Read([NeverRun]);
        Assert.NotNull(reading);
        Assert.Equal(0, reading.Own);
        Assert.True(reading.Entries > 0);
    }

    [Theory]
    [InlineData(1450, "S-1-15-2-1", false, true)]
    [InlineData(1450, "S-1-15-2-1", true, false)]
    [InlineData(1450, null, false, false)]
    [InlineData(5, "S-1-15-2-1", false, false)]
    public void Only_error_1450_for_a_container_without_an_entry_is_a_full_table(int error, string? container, bool hasEntry, bool full) =>
        Assert.Equal(full, SystemResources.IsTableFull(error, container, _ => hasEntry));

    [Fact]
    public void A_container_whose_entry_cannot_be_told_is_not_called_a_full_table() =>
        Assert.False(SystemResources.IsTableFull(1450, "S-1-15-2-1", static _ => null));

    [Fact]
    public void The_full_tables_words_say_nothing_ran_that_trying_again_cannot_help_and_what_does()
    {
        Domain.Errors.ContainmentException failure = SystemResources.NoRoomForNewSandbox("CreateProcessW");

        Assert.Equal(Domain.Errors.ErrorCodes.ContainmentNoRoomForNewSandbox, failure.Code);
        Assert.Contains("nothing was run", failure.Message, StringComparison.Ordinal);
        Assert.Contains("will not help", failure.Message, StringComparison.Ordinal);
        Assert.Contains("sign out of Windows and back in, or restart it", failure.Message, StringComparison.Ordinal);
        Assert.False(SystemResources.IsExhausted(failure));
    }
}
