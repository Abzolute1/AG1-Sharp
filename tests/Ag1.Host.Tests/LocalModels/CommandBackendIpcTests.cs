using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// A backend started by its own command over the pipe (2026-12-13, the owner's wish for Strata as the native backend): the owner adds
/// one and it is listed with its command and can start the library's model; since the desktop later runs that program with the
/// owner's rights, outside every sandbox, an automation connection is refused adding one and every change to a backend, with the role's
/// code, and nothing changes.
/// </summary>
public sealed class CommandBackendIpcTests
{
    private const string Arguments = "-NoProfile -File \"C:\\strata\\Start-DevStrata.ps1\"";

    [Fact]
    public async Task The_owner_adds_a_backend_with_its_own_command_and_automation_may_neither_add_nor_change_one()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string launcher = Path.Combine(bench.NewDirectory("pwsh"), "pwsh.exe");
        await File.WriteAllTextAsync(launcher, "x", TestContext.Current.CancellationToken);
        string model = GgufBuilder.Model("llama", "Tiny", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64).Write(Path.Combine(bench.NewDirectory("models"), "Tiny-Q4_K_M.gguf"));
        _ = await owner.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody(model));

        BackendListBody added = await owner.CallAsync<BackendCommandBody, BackendListBody>(LocalMethods.BackendAddCommand, new BackendCommandBody(launcher, Arguments, "Strata"));
        BackendBody strata = Assert.Single(added.Backends);
        Assert.Equal(("Strata", launcher, Arguments, true, true), (strata.Name, strata.Program, strata.Arguments, strata.Present, strata.IsDefault));
        Assert.Equal("Strata was added; it starts with its own command, and a model's llama.cpp settings are not passed to it.", added.Message);
        LocalModelListBody library = await owner.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody());
        Assert.NotNull(library.Start?.Id);

        // Automation reads the list, and is refused every method that adds or changes a backend.
        Assert.Equal(Shown(added), Shown(await automation.CallAsync<EmptyBody, BackendListBody>(LocalMethods.BackendList, new EmptyBody())));
        string other = Path.Combine(bench.NewDirectory("other"), "cmd.exe");
        await File.WriteAllTextAsync(other, "x", TestContext.Current.CancellationToken);
        await RefusedAsync(automation.CallAsync<BackendCommandBody, BackendListBody>(LocalMethods.BackendAddCommand, new BackendCommandBody(other, "/c calc")));
        await RefusedAsync(automation.CallAsync<BackendAddBody, BackendListBody>(LocalMethods.BackendAdd, new BackendAddBody(Path.GetDirectoryName(other)!)));
        await RefusedAsync(automation.CallAsync<BackendChangeBody, BackendListBody>(LocalMethods.BackendRename, new BackendChangeBody(strata.Id, "Mine")));
        await RefusedAsync(automation.CallAsync<BackendChangeBody, BackendListBody>(LocalMethods.BackendDescribe, new BackendChangeBody(strata.Id, "Mine")));
        await RefusedAsync(automation.CallAsync<BackendChangeBody, BackendListBody>(LocalMethods.BackendSetDefault, new BackendChangeBody(strata.Id)));
        await RefusedAsync(automation.CallAsync<BackendRemoveBody, BackendListBody>(LocalMethods.BackendRemove, new BackendRemoveBody(strata.Id, Force: true)));
        await RefusedAsync(automation.CallAsync<LocalSettingsWriteBody, LocalSettingsBody>(LocalMethods.SettingsWrite, new LocalSettingsWriteBody(library.Start!.Id!, new Dictionary<string, string>(StringComparer.Ordinal), PinBackend: true, BackendId: strata.Id)));
        Assert.Equal(Shown(added), Shown(await owner.CallAsync<EmptyBody, BackendListBody>(LocalMethods.BackendList, new EmptyBody())));

        // The owner may; a program that is not there is refused in words.
        HostCallException missing = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<BackendCommandBody, BackendListBody>(LocalMethods.BackendAddCommand, new BackendCommandBody(Path.Combine(bench.NewDirectory("none"), "absent.exe"))));
        Assert.Equal(ErrorCodes.LocalBackendRefused.Value, missing.Code);
    }

    [Fact]
    public void Every_method_that_adds_or_changes_a_backend_is_the_owners_alone()
    {
        string[] changing = [LocalMethods.BackendAdd, LocalMethods.BackendAddCommand, LocalMethods.BackendRename, LocalMethods.BackendDescribe, LocalMethods.BackendRemove, LocalMethods.BackendSetDefault, LocalMethods.SettingsWrite];

        Assert.All(changing, method => Assert.Contains(method, LocalMethods.OwnerOnly, StringComparer.Ordinal));
        Assert.Contains(LocalMethods.BackendAddCommand, LocalMethods.All, StringComparer.Ordinal);
    }

    private static IEnumerable<(string, string, string?, string?, bool, int)> Shown(BackendListBody listed) =>
        [.. listed.Backends.Select(static backend => (backend.Id, backend.Name, backend.Program, backend.Arguments, backend.IsDefault, backend.PinnedModels.Count))];

    private static async Task RefusedAsync(Task call)
    {
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => call);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
    }
}
