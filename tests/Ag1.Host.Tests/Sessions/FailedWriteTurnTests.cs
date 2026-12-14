using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// The turn of 2026-12-13 that ended with only "The turn failed.": a file a shell command made, a write that expected it absent, a
/// partial read, and a write over it, in full access, on the real tool host and the skill's own recipe. It ends normally: the cause of
/// that failure was not found in this sequence.
/// </summary>
public sealed class FailedWriteTurnTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_write_over_a_file_a_command_made_after_a_partial_read_ends_the_turn_normally()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        string recipe = await File.ReadAllTextAsync(Path.Combine(Ag1.Testing.RepositoryPaths.Root, "skills", "code-to-video", "starter", "recipes", "title.mjs"), Ct);
        Directory.CreateDirectory(Path.Combine(root, "video-film", "recipes"));
        Directory.CreateDirectory(Path.Combine(root, "video-film", "film"));
        await File.WriteAllTextAsync(Path.Combine(root, "video-film", "recipes", "title.mjs"), recipe, Ct);
        string film = Film();
        string write = "{\"path\":\"video-film/film/film.mjs\",\"content\":\"" + JsonEncodedText.Encode(film) + "\"}";
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        await owner.SetModeAsync("full-access");
        var workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c7", "shell", """{"command":"Copy-Item recipes\\title.mjs film\\film.mjs","cwd":"video-film","description":"Copy the recipe"}""")),
            ModelScript.Call(("c8", "write", write)),
            ModelScript.Call(("c9", "read", """{"path":"video-film/film/film.mjs","limit":5}""")),
            ModelScript.Call(("c10", "write", write)),
            ModelScript.Say("Written.")));

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Make the film.");

        Assert.True(result.Outcome == TurnOutcome.EndTurn, $"{result.Outcome} {result.ErrorCode} {result.ErrorMessage}");
        Assert.Equal(film, await File.ReadAllTextAsync(Path.Combine(root, "video-film", "film", "film.mjs"), Ct));
    }

    /// <summary>About 14 KB of module text, as the model's film was.</summary>
    private static string Film()
    {
        var text = new StringBuilder("// \"Wardrobe, assembled\" - a cabinet builds itself in 3D.\nimport { timeline } from './kit/index.mjs';\n\n");
        for (int index = 0; text.Length < 14_000; index++)
        {
            text.Append("function part").Append(index).Append("(t) {\n  const p = [0, ").Append(index).Append(", 1];\n  return { x: Math.sin(t) * p[1], y: Math.cos(t) };\n}\n\n");
        }

        return text.ToString();
    }
}
