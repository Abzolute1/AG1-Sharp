using System.Text;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The call a local model made in the long run of 2026-12-10, refused then with "$/excerpts/0/start: expected an integer": its numbers
/// written as strings are taken, the tool host is sent them as numbers, and the model gets its excerpt.
/// </summary>
public sealed class NumberAsStringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_source_context_call_with_its_lines_written_as_strings_gets_its_excerpt()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("s1", "source_context", """{"excerpts":[{"path":"SPEC.md","start":"91","end":"211"}],"maxChars":14000}""")),
            ModelScript.Say("Read."));
        bench.ShowEveryTool();
        bench.Tools.Files["SPEC.md"] = "# Spec\n";
        string sha = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("# Spec\n"));
        bench.Tools.On("source_context", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, $$"""{"excerpts":[{"path":"SPEC.md","status":"current","file":"file:SPEC.md@sha256:{{sha}}","lines":"91-211","text":"3.1 escapeHtml escapes the apostrophe.","truncated":false}],"chars":38}""")));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read the spec", Ct);

        string sent = Encoding.UTF8.GetString(Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "source_context").ArgsCanonical.Span);
        Assert.Equal("""{"excerpts":[{"end":211,"path":"SPEC.md","start":91}],"maxChars":14000}""", sent);
        ToolResultMessage result = Assert.Single(bench.Model.Requests[^1].ToolResults());
        Assert.False(result.IsError);
        Assert.Contains("3.1 escapeHtml escapes the apostrophe.", result.Content, StringComparison.Ordinal);
    }
}
