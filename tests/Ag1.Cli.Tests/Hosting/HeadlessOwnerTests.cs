using Ag1.Cli.Hosting;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Hosting;

/// <summary>
/// <c>AG1S_DEV_HEADLESS_OWNER=1</c> makes a client without an interactive console ask for the owner role only when its Host serves
/// a data directory other than the user's own default one; for the default, however it is spelled, it asks for what it would ask
/// for with the variable unset. The default is a stand-in in the test's own folder.
/// </summary>
public sealed class HeadlessOwnerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_the_default_directory_a_client_asks_for_the_role_an_unset_variable_gives()
    {
        using StandInProfile profile = StandInProfile.Create();
        string junction = profile.Junction("default-by-junction", profile.DefaultDirectory);
        await using HostBench bench = await HostBench.StartAsync(new FixedVerifier());

        string unset = await RoleAskedAsync(bench, profile, owner: null, dataDirectory: null);
        string[] onDefault =
        [
            await RoleAskedAsync(bench, profile, owner: "1", dataDirectory: null),
            await RoleAskedAsync(bench, profile, owner: "1", dataDirectory: profile.DefaultDirectory.ToUpperInvariant() + "\\"),
            await RoleAskedAsync(bench, profile, owner: "1", dataDirectory: junction),
        ];
        string elsewhere = await RoleAskedAsync(bench, profile, owner: "1", dataDirectory: profile.Elsewhere());

        Assert.Equal(IpcProtocol.AutomationRole, unset);
        Assert.All(onDefault, role => Assert.Equal(unset, role));
        Assert.Equal(IpcProtocol.OwnerRole, elsewhere);
    }

    /// <summary>
    /// The role a client at a terminal that is not interactive asks for, in an environment with these variables: the bench's Host
    /// gives every client the role it asks for, so the role it has is the role it asked for.
    /// </summary>
    private static async Task<string> RoleAskedAsync(HostBench bench, StandInProfile profile, string? owner, string? dataDirectory)
    {
        Func<string, string?> variable = name => name switch
        {
            HostEnvironment.DevHeadlessOwnerVariable => owner,
            HostEnvironment.DataDirectoryVariable => dataDirectory,
            _ => null,
        };
        bool headless = Program.HeadlessOwner(variable, profile.LocalApplicationData);
        var context = new CliContext(new ScriptedTerminal { IsInteractive = false }, new BenchConnector(bench.Options.PipeName), Offline: false, "9.9.9", TimeProvider.System, HeadlessOwner: headless);
        await using HostLink link = (await HostLink.OpenAsync(context, start: false, Ct))!;
        return link.Status.Role;
    }
}
