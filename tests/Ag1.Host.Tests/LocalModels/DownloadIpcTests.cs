using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Sources;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Steps 5 to 7 through the pipe: only an owner starts a download; every subscribed client is told where it is, stage by stage, until
/// it is ready; the model joins the library and its settings are read with their explanations; an automation connection can read the
/// downloads, the backends and the recommended list but change nothing.
/// </summary>
public sealed class DownloadIpcTests
{
    private const string Repository = "Example/Tiny-GGUF";

    [Fact]
    public async Task An_owner_downloads_a_model_every_subscriber_sees_it_through_to_ready_and_automation_only_reads()
    {
        var server = new FakeReleaseServer();
        byte[] tiny = GgufBuilder.Model("llama", "Tiny", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64).Build();
        Serve(server, tiny);
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc, Egress: server, DownloadFolder: null, FreeSpace: static _ => long.MaxValue));
        string models = bench.NewDirectory("models");
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await owner.SubscribeAsync();
        await automation.SubscribeAsync();
        await owner.CallAsync<LocalPathBody, LocalModelListBody>(LocalMethods.ModelScan, new LocalPathBody(models));

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<HuggingFaceDownloadBody, DownloadBody>(LocalMethods.HuggingFaceDownload, new HuggingFaceDownloadBody(Reference: Repository + "/Tiny-Q4_K_M.gguf")));
        DownloadBody started = await owner.CallAsync<HuggingFaceDownloadBody, DownloadBody>(LocalMethods.HuggingFaceDownload, new HuggingFaceDownloadBody(Reference: Repository + "/Tiny-Q4_K_M.gguf"));
        await automation.WaitForAsync<DownloadBody>(LocalMethods.DownloadProgress, body => string.Equals(body.Id, started.Id, StringComparison.Ordinal) && string.Equals(body.Stage, DownloadStages.Ready, StringComparison.Ordinal));
        DownloadListBody listed = await automation.CallAsync<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, new EmptyBody());
        LocalModelListBody library = await automation.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody());
        LocalSettingsBody settings = await automation.CallAsync<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsRead, new LocalModelRefBody(library.Models[0].Id));
        HuggingFaceCatalogBody catalog = await automation.CallAsync<EmptyBody, HuggingFaceCatalogBody>(LocalMethods.HuggingFaceCatalog, new EmptyBody());
        BackendListBody backends = await automation.CallAsync<EmptyBody, BackendListBody>(LocalMethods.BackendList, new EmptyBody());

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Equal(("model", "Tiny-Q4_K_M"), (started.Kind, started.Title));
        IReadOnlyList<DownloadBody> seen = automation.EventsOf<DownloadBody>(LocalMethods.DownloadProgress);
        Assert.Equal(DownloadStages.Resolving, seen[0].Stage);
        Assert.Contains(seen, static report => string.Equals(report.Stage, DownloadStages.Verifying, StringComparison.Ordinal));
        Assert.Equal((DownloadStages.Ready, (long)tiny.Length), (seen[^1].Stage, seen[^1].BytesDone));
        Assert.Equal(started.Id, Assert.Single(listed.Downloads).Id);
        Assert.Equal(("Tiny", "downloaded", models), (library.Models[0].Name, library.Models[0].Source, library.DownloadFolder));
        Assert.All(settings.Settings, static setting => Assert.False(string.IsNullOrWhiteSpace(setting.Explanation)));
        Assert.Equal(HuggingFaceMethods.Recommended.Count, catalog.Models.Count);
        Assert.Empty(backends.Backends);
    }

    private static void Serve(FakeReleaseServer server, byte[] tiny)
    {
        server.ServeText($"{HuggingFaceHub.Origin}/api/models/{Repository}", """{ "gated": false, "private": false, "cardData": { "license": "apache-2.0" } }""");
        server.ServeText($"{HuggingFaceHub.Origin}/api/models/{Repository}/tree/main?recursive=true", $$"""
            [ { "type": "file", "path": "Tiny-Q4_K_M.gguf", "size": {{tiny.Length}}, "lfs": { "oid": "{{Convert.ToHexStringLower(SHA256.HashData(tiny))}}" } } ]
            """);
        server.Serve(HuggingFaceHub.Url(Repository, "Tiny-Q4_K_M.gguf"), tiny);
    }
}
