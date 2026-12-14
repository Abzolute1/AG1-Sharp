using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Testing;
using Ag1.Tools.Arguments;
using Ag1.Tools.Catalog;
using Ag1.Tools.Data;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// Design spec P3.4 contract 6: a tool call's arguments are validated against the schema; a failure is a
/// typed tool error and no operation. What passes is the model's own arguments in canonical form.
/// </summary>
public sealed class PrepareTests
{
    private const string Hex = "ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73";

    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    public static TheoryData<string, string> ValidCalls => new()
    {
        { "read", """{"path":"src/app.cs"}""" },
        { "read", """{"limit":2000,"offset":1,"path":"a.txt"}""" },
        { "ls", "{}" },
        { "ls", """{"depth":3,"path":"docs"}""" },
        { "grep", """{"pattern":"NOTE"}""" },
        { "grep", """{"glob":"src/**/*.cs","ignoreCase":true,"maxMatches":500,"path":"src","pattern":"^\\s*return\\b"}""" },
        { "find", """{"glob":"*.md"}""" },
        { "find", """{"glob":"docs/**","maxResults":1000,"path":"docs"}""" },
        { "write", """{"content":"hello\n","expectedSha256":"absent","path":"new.txt"}""" },
        { "write", """{"content":"","expectedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","path":"a\\b.txt"}""" },
        { "edit", """{"edits":[{"newText":"b","oldText":"a"},{"newText":"","oldText":"c","replaceAll":true}],"expectedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","path":"a.txt"}""" },
        { "shell", """{"command":"Get-ChildItem"}""" },
        { "shell", """{"command":"dir /b","cwd":"src","shell":"cmd","timeoutMs":600000}""" },
    };

    public static TheoryData<string, string, string> InvalidCalls => new()
    {
        { "read", "{}", "$: 'path' is required" },
        { "read", """{"path":""}""", "$/path: expected at least 1 characters" },
        { "read", """{"path":"a","limit":2001}""", "$/limit: expected an integer from 1 to 2000" },
        { "read", """{"path":"a","offset":0}""", "$/offset: expected an integer from 1 to" },
        { "read", """{"path":"a","encoding":"utf8"}""", "'encoding' is not an argument of this tool" },
        { "read", """{"path":"../outside.txt"}""", "$/path: the path is refused" },
        { "read", "[]", "$: expected an object" },
        { "read", "null", "$: expected an object" },
        { "ls", """{"depth":4}""", "$/depth: expected an integer from 1 to 3" },
        { "ls", """{"path":"C:\\Windows"}""", "$/path: the path is refused" },
        { "grep", """{"pattern":"(unclosed"}""", "The pattern is not a regular expression" },
        { "grep", """{"pattern":"x","glob":"/rooted"}""", "A glob is a relative pattern" },
        { "grep", """{"pattern":"x","maxMatches":501}""", "$/maxMatches: expected an integer from 1 to 500" },
        { "find", """{"glob":"../*"}""", "A glob is a relative pattern" },
        { "find", """{"glob":"*","maxResults":1001}""", "$/maxResults: expected an integer from 1 to 1000" },
        // The schema leaves it out since row D-P8-104 (the harness fills it in from the session's record); the tool's own check still refuses a write without it.
        { "write", """{"path":"a.txt","content":"x"}""", "$/expectedSha256: expected the sha256 read returned for the file" },
        { "write", """{"path":"a.txt","content":"x","expectedSha256":"none"}""", "$/expectedSha256: expected at least 6 characters" },
        { "write", """{"path":"a.txt","content":"x","expectedSha256":"ABSENT"}""", "$/expectedSha256: expected the sha256 read returned for the file (64 lowercase hex digits), or the word absent for a new file" },
        { "write", """{"path":"a.txt","content":"x","expectedSha256":"absent","preview":true}""", "'preview' is not an argument of this tool" },
        { "write", """{"path":"con.txt","content":"x","expectedSha256":"absent"}""", "$/path: the path is refused" },
        // The state an edit is made on is the Kernel's dry run's alone (2026-12-11): a model that names it is refused before anything runs.
        { "edit", """{"path":"a.txt","expectedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","previewedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","edits":[{"oldText":"a","newText":"b"}]}""", "'previewedSha256' is not an argument of this tool" },
        { "edit", """{"path":"a.txt","expectedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","preview":true,"edits":[{"oldText":"a","newText":"b"}]}""", "'preview' is not an argument of this tool" },
        { "edit", """{"path":"a.txt","expectedSha256":"absent","edits":[{"oldText":"a","newText":"b"}]}""", "$/expectedSha256: expected at least 64 characters" },
        { "edit", """{"path":"a.txt","expectedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","edits":[]}""", "$/edits: expected 1 to 64 items" },
        { "edit", """{"path":"a.txt","expectedSha256":"ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","edits":[{"oldText":"","newText":"b"}]}""", "$/edits/0/oldText: expected at least 1 characters" },
        { "edit", """{"path":"a.txt","expectedSha256":"Xd7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73","edits":[{"oldText":"a","newText":"b"}]}""", "$/expectedSha256: expected the sha256 read returned for the file (64 lowercase hex digits)" },
        { "shell", """{"command":""}""", "$/command: expected at least 1 characters" },
        { "shell", """{"command":"ls","shell":"bash"}""", "$/shell: expected one of cmd, powershell" },
        { "shell", """{"command":"ls","timeoutMs":600001}""", "$/timeoutMs: expected an integer from 1000 to 600000" },
        { "shell", """{"command":"ls","cwd":"..\\up"}""", "$/cwd: the path is refused" },
        { "shell", """{"command":"ls","tier":"T4"}""", "'tier' is not an argument of this tool" },
    };

    [Theory]
    [MemberData(nameof(ValidCalls))]
    public void Valid_arguments_are_kept_exactly_as_the_model_gave_them_in_canonical_form(string tool, string arguments)
    {
        Assert.True(Catalog.TryPrepare(tool, Json(arguments), out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);

        Assert.Equal(tool, call.Entry.Name);
        Assert.True(CanonicalJson.IsCanonical(call.ArgsCanonical.Span));
        Assert.Equal(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments)), call.ArgsCanonical.ToArray());
        Assert.Equal(arguments, Encoding.UTF8.GetString(call.ArgsCanonical.Span));
    }

    [Theory]
    [MemberData(nameof(InvalidCalls))]
    public void Arguments_that_break_the_schema_are_a_typed_error_that_says_what_is_wrong(string tool, string arguments, string problem)
    {
        Assert.False(Catalog.TryPrepare(tool, Json(arguments), out PreparedToolCall? call, out ToolFailure? failure));

        Assert.Null(call);
        Assert.Equal((ErrorCodes.ToolArgumentsInvalid.Value, ErrorClass.Validation), (failure.Code, failure.Class));
        Assert.StartsWith($"The arguments of '{tool}' are not valid: ", failure.Message, StringComparison.Ordinal);
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tool_that_does_not_exist_is_a_typed_error_that_names_the_tools()
    {
        Assert.False(Catalog.TryPrepare("delete_everything\u001b[2J'", Json("{}"), out _, out ToolFailure? failure));

        Assert.Equal((ErrorCodes.ToolUnknown.Value, ErrorClass.Validation), (failure.Code, failure.Class));
        Assert.Equal("'delete_everything?[2J?' is not a tool. The tools are: read, ls, grep, find, write, edit, shell, task_state, todo, artifact, memory, episode, source_context, repo, job, task, check, submit_plan, complete, submit_summary, web_search, web_fetch, web_download, mcp_search, mcp_call, github, preview, mockup.", failure.Message);
    }

    [Fact]
    public void Arguments_too_large_for_one_canonical_document_are_refused()
    {
        string content = new('x', CanonicalJson.MaxInputBytes);

        Assert.False(Catalog.TryPrepare("write", Json("{\"path\":\"big.txt\",\"expectedSha256\":\"absent\",\"content\":\"" + content + "\"}"), out _, out ToolFailure? failure));

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure.Code);
        Assert.StartsWith("The arguments of 'write' cannot be used: ", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tool_that_changes_a_file_also_has_the_same_arguments_marked_as_a_preview()
    {
        Assert.True(Catalog.TryPrepare("write", Json("""{"path":"a.txt","content":"x","expectedSha256":"absent"}"""), out PreparedToolCall? write, out _));
        Assert.True(Catalog.TryPrepare("edit", Json("{\"path\":\"a.txt\",\"expectedSha256\":\"" + Hex + "\",\"edits\":[{\"oldText\":\"a\",\"newText\":\"b\"}]}"), out PreparedToolCall? edit, out _));
        Assert.True(Catalog.TryPrepare("read", Json("""{"path":"a.txt"}"""), out PreparedToolCall? read, out _));

        Assert.Equal("""{"content":"x","expectedSha256":"absent","path":"a.txt","preview":true}""", Encoding.UTF8.GetString(write.PreviewArgsCanonical!.Value.Span));
        Assert.True(ToolJson.ReadArguments<WriteArguments>(write.PreviewArgsCanonical.Value.Span).Preview);
        Assert.Null(ToolJson.ReadArguments<WriteArguments>(write.ArgsCanonical.Span).Preview);
        Assert.True(ToolJson.ReadArguments<EditArguments>(edit.PreviewArgsCanonical!.Value.Span).Preview);
        Assert.NotEqual(
            ActionDigests.ComputeArgsDigest("write", write.ArgsCanonical.Span),
            ActionDigests.ComputeArgsDigest("write", write.PreviewArgsCanonical.Value.Span));
        Assert.Null(read.PreviewArgsCanonical);
    }

    [Fact]
    public void A_call_carries_its_time_limit_and_the_arguments_user_rules_may_test()
    {
        Assert.True(Catalog.TryPrepare("shell", Json("""{"command":"build.cmd --all","shell":"cmd","cwd":"build","timeoutMs":5000}"""), out PreparedToolCall? timed, out _));
        Assert.True(Catalog.TryPrepare("shell", Json("""{"command":"Get-Date"}"""), out PreparedToolCall? plain, out _));
        Assert.True(Catalog.TryPrepare("write", Json("""{"path":"docs/a.md","content":"secret words","expectedSha256":"absent"}"""), out PreparedToolCall? write, out _));
        Assert.True(Catalog.TryPrepare("grep", Json("""{"pattern":"password","glob":"*.env"}"""), out PreparedToolCall? grep, out _));

        Assert.Equal((5_000, 120_000, 120_000), (timed.TimeoutMs, plain.TimeoutMs, write.TimeoutMs));
        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["shell"] = "cmd", ["cwd"] = "build" }, timed.RuleArguments);
        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["shell"] = "powershell" }, plain.RuleArguments);
        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = "docs/a.md" }, write.RuleArguments);
        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["glob"] = "*.env" }, grep.RuleArguments);
    }

    [Fact]
    public void Every_lexically_hostile_path_is_refused_by_every_tool_that_takes_a_path_before_any_operation_exists()
    {
        using JsonDocument fixture = JsonDocument.Parse(File.ReadAllText(RepositoryPaths.Fixture("paths", "hostile.json")));
        string[] hostile = [.. fixture.RootElement.GetProperty("paths").EnumerateArray()
            .Where(static entry => string.Equals(entry.GetProperty("stage").GetString(), "lexical", StringComparison.Ordinal) && entry.TryGetProperty("path", out _))
            .Select(static entry => entry.GetProperty("path").GetString()!)];

        Assert.True(hostile.Length >= 30, $"only {hostile.Length} lexical paths in the fixture");
        foreach (string path in hostile.Where(static path => path.Length > 0))
        {
            string quoted = JsonSerializer.Serialize(path, PathJson.Default.String);
            (string Tool, string Arguments)[] calls =
            [
                ("read", $$"""{"path":{{quoted}}}"""),
                ("ls", $$"""{"path":{{quoted}}}"""),
                ("grep", $$"""{"pattern":"x","path":{{quoted}}}"""),
                ("find", $$"""{"glob":"*","path":{{quoted}}}"""),
                ("write", $$"""{"path":{{quoted}},"content":"x","expectedSha256":"absent"}"""),
                ("edit", $$"""{"path":{{quoted}},"expectedSha256":"{{Hex}}","edits":[{"oldText":"a","newText":"b"}]}"""),
                ("shell", $$"""{"command":"dir","cwd":{{quoted}}}"""),
            ];
            // Also by a catalog that forgives absolute paths below its workspace's root (audit T8).
            foreach (ToolCatalog catalog in new[] { Catalog, Catalog.ForWorkspace(@"C:\work\app") })
            {
                foreach ((string tool, string arguments) in calls)
                {
                    if (catalog.TryPrepare(tool, Json(arguments), out PreparedToolCall? prepared, out ToolFailure? failure))
                    {
                        // Only ./x is forgiven (audit T8): it names x below the root, and the call carries x, which the resolver judges.
                        Assert.True(path is "./x" && tool is not "shell", $"{tool} accepted {quoted}");
                        Assert.Equal("x", JsonDocument.Parse(prepared.ArgsCanonical).RootElement.GetProperty("path").GetString());
                        continue;
                    }

                    Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure.Code);
                }
            }
        }
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
