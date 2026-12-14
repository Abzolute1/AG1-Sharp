using Ag1.Contracts.Ipc;

namespace Ag1.Host.Tests.Providers.Choice;

/// <summary>
/// The provider when the process's environment has none (plan revision 140): a Host started by a program older than the
/// user's setting did not inherit it and had no model. It is then read from the user's saved environment; never offline, and no
/// other variable is.
/// </summary>
public sealed class SavedProviderTests
{
    [Theory]
    [InlineData("anthropic", null, "anthropic")]
    [InlineData(null, null, "local")]
    [InlineData("", null, "local")]
    [InlineData(null, "1", null)]
    public void The_provider_comes_from_the_process_then_the_users_saved_environment_and_never_offline(string? process, string? offline, string? expected)
    {
        string? Process(string name) =>
            string.Equals(name, HostEnvironment.ProviderVariable, StringComparison.Ordinal) ? process
            : string.Equals(name, HostEnvironment.OfflineVariable, StringComparison.Ordinal) ? offline
            : null;

        Assert.Equal(expected, HostOptions.Variable(HostEnvironment.ProviderVariable, Process, static _ => "local"));
    }

    [Fact]
    public void No_other_variable_is_read_from_the_saved_environment() =>
        Assert.Null(HostOptions.Variable(HostEnvironment.DataDirectoryVariable, static _ => null, static _ => @"C:\elsewhere"));
}
