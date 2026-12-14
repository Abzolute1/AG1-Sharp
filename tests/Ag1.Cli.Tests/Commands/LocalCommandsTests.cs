using System.Security.Cryptography;
using Ag1.Cli.Tests.Support;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Sources;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// Step 8 of the local-model brief (2026-12-03): <c>ag1s local models|backends|download|spec</c> in plain words against a real Host whose
/// local models see the owner's PC and a stand-in release server; a download is followed on one progress line to its end.
/// </summary>
public sealed class LocalCommandsTests
{
    private const string Repository = "Example/Tiny-GGUF";

    [Fact]
    public async Task A_model_is_added_listed_with_its_fit_shown_and_its_settings_changed_in_plain_words()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        string file = Tiny().Write(Path.Combine(bench.NewDirectory("models"), "Tiny-Q4_K_M.gguf"));

        (int added, ScriptedTerminal adding) = await AgAsync(bench, "local", "models", "add", file);
        string id = adding.Output.Split(' ')[0];
        (int listed, ScriptedTerminal listing) = await AgAsync(bench, "local", "models");
        (int shown, ScriptedTerminal showing) = await AgAsync(bench, "local", "models", "show", id);
        (int changed, ScriptedTerminal changing) = await AgAsync(bench, "local", "models", "settings", id, "--set", "contextLength=2K", "--set", "kvCacheType=q8_0");
        (int bad, ScriptedTerminal refusing) = await AgAsync(bench, "local", "models", "settings", id, "--set", "extraArguments=--host 0.0.0.0");
        (int spec, ScriptedTerminal specs) = await AgAsync(bench, "local", "spec");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure, ExitCodes.Success), (added, listed, shown, changed, bad, spec));
        Assert.Matches("^[0-9a-f]{16}  Tiny  ", adding.Output);
        Assert.Contains("Fits fully on the NVIDIA GeForce RTX 4080", listing.Output, StringComparison.Ordinal);
        Assert.Contains("This PC: NVIDIA GeForce RTX 4080 (16 GB, ", listing.Output, StringComparison.Ordinal);
        Assert.Contains("Quantisation    Q4_K_M", showing.Output, StringComparison.Ordinal);
        Assert.Contains("Context length: 2048  (yours; suggested 4096)", changing.Output, StringComparison.Ordinal);
        Assert.Contains("    contextLength. How many tokens of the conversation the model can see at once.", changing.Output, StringComparison.Ordinal);
        Assert.Contains("--ctx-size 2048", changing.Output, StringComparison.Ordinal);
        Assert.Contains("--cache-type-k q8_0 --cache-type-v q8_0", changing.Output, StringComparison.Ordinal);
        Assert.Contains("'--host' is set by AG1 Sharp itself", Assert.Single(refusing.Errors), StringComparison.Ordinal);
        Assert.StartsWith("This PC: NVIDIA GeForce RTX 4080", specs.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_model_the_local_server_starts_with_is_marked_and_another_is_chosen_with_use()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        string backend = bench.NewDirectory("llama");
        await File.WriteAllTextAsync(Path.Combine(backend, "llama-server.exe"), "x", TestContext.Current.CancellationToken);
        string models = bench.NewDirectory("models");
        (_, ScriptedTerminal first) = await AgAsync(bench, "local", "models", "add", Tiny().Write(Path.Combine(models, "Tiny-Q4_K_M.gguf")));
        (_, ScriptedTerminal second) = await AgAsync(bench, "local", "models", "add", GgufBuilder.Model("llama", "Other", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64).Write(Path.Combine(models, "Other-Q4_K_M.gguf")));
        (int added, _) = await AgAsync(bench, "local", "backends", "add", backend);
        string tiny = first.Output.Split(' ')[0];
        string other = second.Output.Split(' ')[0];

        (int listed, ScriptedTerminal before) = await AgAsync(bench, "local", "models");
        (int used, ScriptedTerminal choosing) = await AgAsync(bench, "local", "models", "use", other);
        (int unknown, ScriptedTerminal refusing) = await AgAsync(bench, "local", "models", "use", "0000000000000000");
        (int helped, ScriptedTerminal help) = await AgAsync(bench, "--help");
        System.CommandLine.Command use = global::Ag1.Cli.Commands.LocalModelCommands.Models(new CliContext(new ScriptedTerminal(), new BenchConnector(pipeName: null), Offline: true, "9.9.9", TimeProvider.System)).Subcommands.Single(static command => string.Equals(command.Name, "use", StringComparison.Ordinal));

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure, ExitCodes.Success), (added, listed, used, unknown, helped));
        Assert.Equal("id", Assert.Single(use.Arguments).Name);
        Assert.Matches($"(?m)^\\* {tiny}  Tiny  ", before.Output);
        Assert.Matches($"(?m)^  {other}  Other  ", before.Output);
        Assert.Contains("\n* starts with the local server. Choose another with:  ag1s local models use <id>\n", before.Output, StringComparison.Ordinal);
        Assert.Matches($"(?m)^  {tiny}  Tiny  ", choosing.Output);
        Assert.Matches($"(?m)^\\* {other}  Other  ", choosing.Output);
        Assert.Contains("No model in the library has the id '0000000000000000'.", Assert.Single(refusing.Errors), StringComparison.Ordinal);
        Assert.Contains("ag1s local models use <id>             Start the local server with this model.\n", help.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_model_download_is_followed_on_one_progress_line_to_ready()
    {
        var server = new FakeReleaseServer();
        byte[] tiny = Tiny().Build();
        server.ServeText($"{HuggingFaceHub.Origin}/api/models/{Repository}", """{ "gated": false, "private": false }""");
        server.ServeText($"{HuggingFaceHub.Origin}/api/models/{Repository}/tree/main?recursive=true", $$"""[ { "type": "file", "path": "Tiny-Q4_K_M.gguf", "size": {{tiny.Length}}, "lfs": { "oid": "{{Convert.ToHexStringLower(SHA256.HashData(tiny))}}" } } ]""");
        server.Serve(HuggingFaceHub.Url(Repository, "Tiny-Q4_K_M.gguf"), tiny);
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc, Egress: server, FreeSpace: static _ => long.MaxValue));
        string models = bench.NewDirectory("models");

        (int downloaded, ScriptedTerminal downloading) = await AgAsync(bench, "local", "download", "model", Repository + "/Tiny-Q4_K_M.gguf", "--folder", models);
        (int listed, ScriptedTerminal listing) = await AgAsync(bench, "local", "download");

        Assert.Empty(downloading.Errors);
        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (downloaded, listed));
        Assert.Contains("Tiny-Q4_K_M (download d1)", downloading.Output, StringComparison.Ordinal);
        Assert.Contains("\rFinding the file", downloading.Output, StringComparison.Ordinal);
        Assert.Contains($"Ready. Tiny is in the library: {Path.Combine(models, "Tiny-Q4_K_M.gguf")}.", downloading.Output, StringComparison.Ordinal);
        Assert.Contains("Ready  [########################]  100%", listing.Output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(models, "Tiny-Q4_K_M.gguf")));
    }

    [Fact]
    public async Task Backends_are_added_named_described_and_removed_and_a_download_needs_an_owner()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        string folder = bench.NewDirectory("llama-b12606-bin-win-vulkan-x64");
        await File.WriteAllTextAsync(Path.Combine(folder, "llama-server.exe"), "x", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "ggml-vulkan.dll"), "x", TestContext.Current.CancellationToken);

        (int added, ScriptedTerminal adding) = await AgAsync(bench, "local", "backends", "add", folder);
        (int renamed, _) = await AgAsync(bench, "local", "backends", "rename", "1", "Laptop build");
        (int described, ScriptedTerminal describing) = await AgAsync(bench, "local", "backends", "describe", "1", "Known good on Vulkan.");
        (int removed, ScriptedTerminal removing) = await AgAsync(bench, "local", "backends", "remove", "1");
        var piped = new ScriptedTerminal { IsInteractive = false };
        int refused = await RunTests.AgAsync(bench, piped, offline: true, "local", "download", "llamacpp", "--plan");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure), (added, renamed, described, removed, refused));
        Assert.Contains("llama.cpp b12606 (Vulkan) was added; its folder is used where it is.", adding.Output, StringComparison.Ordinal);
        Assert.Contains("* 1   Laptop build  (Vulkan, b12606, yours, used where it is)", describing.Output, StringComparison.Ordinal);
        Assert.Contains("      Known good on Vulkan.", describing.Output, StringComparison.Ordinal);
        Assert.Contains($"Laptop build was removed from the list; its folder {folder} was left as it is.", removing.Output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(folder, "llama-server.exe")));
        Assert.Contains("'llamacpp.plan' is accepted only from an owner connection", Assert.Single(piped.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_backend_with_its_own_command_is_added_listed_with_that_command_made_the_default_and_refused_to_automation()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        string folder = bench.NewDirectory("llama");
        await File.WriteAllTextAsync(Path.Combine(folder, "llama-server.exe"), "x", TestContext.Current.CancellationToken);
        string launcher = Path.Combine(bench.NewDirectory("pwsh"), "pwsh.exe");
        await File.WriteAllTextAsync(launcher, "x", TestContext.Current.CancellationToken);
        const string Arguments = "-NoProfile -File C:\\strata\\Start-DevStrata.ps1";

        (int first, _) = await AgAsync(bench, "local", "backends", "add", folder);
        (int added, ScriptedTerminal adding) = await AgAsync(bench, "local", "backends", "add-command", launcher, "--arguments", Arguments, "--name", "Strata");
        (int made, ScriptedTerminal making) = await AgAsync(bench, "local", "backends", "default", "2");
        (int listed, ScriptedTerminal listing) = await AgAsync(bench, "local", "backends");
        var piped = new ScriptedTerminal { IsInteractive = false };
        int refused = await RunTests.AgAsync(bench, piped, offline: true, "local", "backends", "add-command", launcher, "--arguments", "/c calc");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure), (first, added, made, listed, refused));
        Assert.Contains("Strata was added; it starts with its own command, and a model's llama.cpp settings are not passed to it.", adding.Output, StringComparison.Ordinal);
        Assert.Contains("Strata is the default now", making.Output, StringComparison.Ordinal);
        Assert.Contains("* 2   Strata  (starts with its own command; llama.cpp settings are not passed to it)\n", listing.Output, StringComparison.Ordinal);
        Assert.Contains($"      Command: \"{launcher}\" {Arguments}\n", listing.Output, StringComparison.Ordinal);
        Assert.Contains("  1   llama.cpp", listing.Output, StringComparison.Ordinal);
        Assert.Contains("'backend.command.add' is accepted only from an owner connection", Assert.Single(piped.Errors), StringComparison.Ordinal);
    }

    private static GgufBuilder Tiny() => GgufBuilder.Model("llama", "Tiny", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64);

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true, Width = 120 };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
