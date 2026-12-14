using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Steps 1 and 2 of the local-model brief (2026-12-03) through the pipe: the owner adds a model and sees its fit on this PC; an
/// automation connection reads the library and the PC but cannot change the library.
/// </summary>
public sealed class LibraryIpcTests
{
    [Fact]
    public async Task The_owner_adds_a_model_and_every_client_reads_it_with_its_fit_but_only_the_owner_changes_the_library()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        string file = GgufBuilder.Model("llama", "Bench Model", layers: 2, context: 8_192)
            .Text("tokenizer.chat_template", "{{ x }}")
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64)
            .Write(Path.Combine(bench.NewDirectory("models"), "Bench-Model-Q4_K_M.gguf"));
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        LocalModelBody added = await owner.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody(file));
        LocalModelListBody listed = await automation.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody());
        LocalModelDetailBody shown = await automation.CallAsync<LocalModelRefBody, LocalModelDetailBody>(LocalMethods.ModelShow, new LocalModelRefBody(added.Id));
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<LocalModelRefBody, LocalModelListBody>(LocalMethods.ModelRemove, new LocalModelRefBody(added.Id)));
        LocalModelListBody removed = await owner.CallAsync<LocalModelRefBody, LocalModelListBody>(LocalMethods.ModelRemove, new LocalModelRefBody(added.Id));

        Assert.Equal(("Bench Model", "llama", "Q4_K_M", 8_192L, true), (added.Name, added.Architecture, added.Quantisation, added.TrainedContext, added.ChatTemplate));
        Assert.Equal(FitVerdicts.Gpu, added.Fit!.Verdict);
        Assert.Equal(8_192, added.Fit.Suggested!.ContextLength);
        Assert.StartsWith("Fits fully on the NVIDIA GeForce RTX 4080", added.Fit.Words, StringComparison.Ordinal);
        Assert.Equal(added, Assert.Single(listed.Models), LocalModelBodyComparer.Instance);
        Assert.Equal(("NVIDIA GeForce RTX 4080", 12, "616.92"), (listed.Machine.GpuUsed, listed.Machine.PhysicalCores, listed.Machine.Gpus[0].DriverVersion));
        Assert.Equal(added.Id, shown.Model.Id);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Empty(removed.Models);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task A_path_that_is_not_full_or_not_a_model_is_refused_with_words_the_owner_can_act_on()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        TestClient owner = await bench.ConnectAsync();

        HostCallException relative = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody("model.gguf")));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<LocalModelRefBody, LocalModelDetailBody>(LocalMethods.ModelShow, new LocalModelRefBody("0000000000000000")));

        Assert.Equal(ErrorCodes.LocalModelUnreadable.Value, relative.Code);
        Assert.Contains("full path", relative.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.LocalModelUnknown.Value, unknown.Code);
    }

    /// <summary>Two model bodies are the same model with the same facts and fit.</summary>
    private sealed class LocalModelBodyComparer : IEqualityComparer<LocalModelBody>
    {
        public static readonly LocalModelBodyComparer Instance = new();

        public bool Equals(LocalModelBody? x, LocalModelBody? y) =>
            x is not null && y is not null && string.Equals(x.Id, y.Id, StringComparison.Ordinal) && string.Equals(x.Path, y.Path, StringComparison.Ordinal)
            && x.Bytes == y.Bytes && string.Equals(x.Fit?.Words, y.Fit?.Words, StringComparison.Ordinal);

        public int GetHashCode(LocalModelBody obj) => StringComparer.Ordinal.GetHashCode(obj.Id);
    }
}
