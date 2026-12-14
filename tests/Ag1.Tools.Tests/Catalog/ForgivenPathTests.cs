using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// Path arguments in the forms models write (plan revision 76, design notes C20): only forms the
/// textual rules refuse are rewritten, the rules judge what they become, and a failed path says which tool to use next.
/// </summary>
public sealed class ForgivenPathTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();
    private static readonly Sha256Digest Result = Sha256Digest.Compute("result"u8);

    [Theory]
    [InlineData("ws:/src/a.txt", false, "src/a.txt")]
    [InlineData("WS:src/a.txt", false, "src/a.txt")]
    [InlineData("ws:\\src\\a.txt", false, "src\\a.txt")]
    [InlineData("/src/a.txt", false, "/src/a.txt")]
    [InlineData("\\Windows\\win.ini", false, "\\Windows\\win.ini")]
    [InlineData("./src/a.txt", false, "src/a.txt")]
    [InlineData(".\\src\\a.txt", false, "src\\a.txt")]
    [InlineData("./x", true, "x")]
    [InlineData(".//x", true, ".//x")]
    [InlineData("./", false, "./")]
    [InlineData("src/", false, "src")]
    [InlineData("ws:/src/", true, "src")]
    [InlineData("ws:/", true, null)]
    [InlineData("/", true, null)]
    [InlineData(".", true, null)]
    [InlineData("./", true, null)]
    [InlineData("", true, null)]
    [InlineData("ws:/", false, "ws:/")]
    [InlineData("", false, "")]
    [InlineData(".", false, ".")]
    [InlineData("//server/share", true, "//server/share")]
    [InlineData("ws://server/share", true, "ws://server/share")]
    [InlineData("/../outside.txt", false, "/../outside.txt")]
    [InlineData("./../outside.txt", false, "./../outside.txt")]
    [InlineData("C:\\Windows", true, "C:\\Windows")]
    [InlineData("a//", true, "a//")]
    [InlineData("src/a.txt", false, "src/a.txt")]
    [InlineData("@src/a.txt", false, "@src/a.txt")]
    public void Only_a_refused_form_is_rewritten_and_only_into_one_the_rules_accept(string path, bool optional, string? expected) =>
        Assert.Equal(expected, ForgivenPaths.Forgive(path, optional));

    [Theory]
    [InlineData("ls", """{"path":"ws:/"}""", "{}")]
    [InlineData("ls", """{"depth":2,"path":""}""", """{"depth":2}""")]
    [InlineData("grep", """{"path":"ws:/src/","pattern":"NOTE"}""", """{"path":"src","pattern":"NOTE"}""")]
    [InlineData("ls", """{"path":"."}""", "{}")]
    [InlineData("find", """{"glob":"*.cs","path":"/"}""", """{"glob":"*.cs"}""")]
    [InlineData("read", """{"path":"ws:/src/a.txt"}""", """{"path":"src/a.txt"}""")]
    [InlineData("write", """{"content":"x","expectedSha256":"absent","path":"notes/"}""", """{"content":"x","expectedSha256":"absent","path":"notes"}""")]
    [InlineData("read", """{"path":"src/a.txt"}""", """{"path":"src/a.txt"}""")]
    [InlineData("read", """{"path":"./src/a.txt"}""", """{"path":"src/a.txt"}""")]
    public void The_catalog_prepares_the_forgiven_arguments(string tool, string arguments, string canonical)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.True(Catalog.TryPrepare(tool, given.RootElement, out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);
        Assert.Equal(canonical, Encoding.UTF8.GetString(call.ArgsCanonical.Span));
    }

    [Theory]
    [InlineData("read", """{"path":"/../outside.txt"}""", "because it starts at a drive or at the root of one, and is not a path inside the workspace")]
    [InlineData("read", """{"path":"a/../b.txt"}""", "because it has a . or .. part; paths never step out of a folder")]
    [InlineData("read", """{"path":"/src/a.txt"}""", "because it starts at a drive or at the root of one, and is not a path inside the workspace")]
    [InlineData("read", """{"path":".//a.txt"}""", "because it has a . or .. part; paths never step out of a folder")]
    [InlineData("read", """{"path":"./../a.txt"}""", "because it has a . or .. part; paths never step out of a folder")]
    [InlineData("ls", """{"path":"C:\\Windows"}""", "because it starts at a drive or at the root of one, and is not a path inside the workspace")]
    [InlineData("write", """{"path":"con.txt","content":"x","expectedSha256":"absent"}""", "because a part of it is a device name such as CON or NUL")]
    [InlineData("read", """{"path":"src/a:b.txt"}""", "because it has a colon")]
    public void A_path_still_refused_says_why_in_words_and_what_to_give(string tool, string arguments, string why)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.False(Catalog.TryPrepare(tool, given.RootElement, out _, out ToolFailure? failure));
        Assert.Contains("$/path: the path is refused " + why + ". Give a path relative to the workspace root, with / between folders, for example src/app.cs", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_catalog_for_a_workspace_prepares_an_absolute_path_below_its_root_as_the_relative_path()
    {
        ToolCatalog rooted = Catalog.ForWorkspace(@"C:\work\app");
        using JsonDocument inside = JsonDocument.Parse("""{"path":"C:\\work\\app\\src\\a.txt"}""");
        using JsonDocument outside = JsonDocument.Parse("""{"path":"C:\\work\\other\\a.txt"}""");

        Assert.True(rooted.TryPrepare("read", inside.RootElement, out PreparedToolCall? call, out _));
        Assert.Equal("""{"path":"src/a.txt"}""", Encoding.UTF8.GetString(call.ArgsCanonical.Span));
        Assert.False(rooted.TryPrepare("read", outside.RootElement, out _, out ToolFailure? refused));
        Assert.Contains("is not a path inside the workspace", refused.Message, StringComparison.Ordinal);
        Assert.False(Catalog.TryPrepare("read", inside.RootElement, out _, out _));
    }

    [Fact]
    public void What_a_model_is_offered_is_the_same_whatever_the_root()
    {
        // The tool definitions are part of the cache prefix and every request digest: a session's root must not reach them (T8).
        byte[] global = ModelCodec.EncodeTools([.. Catalog.Entries.Select(static entry => entry.ToDefinition())]);
        foreach (IToolCatalog rooted in new IToolCatalog[] { Catalog.ForWorkspace(@"C:\work\app"), ((IToolCatalog)Catalog).ForWorkspace(@"D:\elsewhere") })
        {
            Assert.Equal(global, ModelCodec.EncodeTools([.. rooted.Entries.Select(static entry => entry.ToDefinition())]));
        }
    }

    [Theory]
    [InlineData("read", "AG1-PTH-005", "Next: use ls on its folder, or find to locate it, before trying again.\n")]
    [InlineData("ls", "AG1-PTH-005", "Next: use ls on its folder, or find to locate it, before trying again.\n")]
    [InlineData("ls", "AG1-PTH-012", "Next: that is a file; use read for a file, or give its folder as path.\n")]
    [InlineData("grep", "AG1-PTH-012", "Next: that is a file; use read for a file, or give its folder as path.\n")]
    [InlineData("read", "AG1-PTH-012", "Next: that is a folder; use ls to list it, then read one of its files.\n")]
    [InlineData("edit", "AG1-PTH-012", "Next: that is a folder; use ls to list it, then read one of its files.\n")]
    public void A_failed_path_names_the_tool_to_use_next(string tool, string code, string next)
    {
        string text = Catalog.Render(Failed(tool, code, "'x' does not exist."), Result);

        Assert.Equal($"error: Validation ({code}): 'x' does not exist.\n{next}", text[..Math.Min(text.Length, $"error: Validation ({code}): 'x' does not exist.\n{next}".Length)]);
    }

    [Theory]
    [InlineData("shell", "AG1-PTH-005")]
    [InlineData("read", "AG1-PTH-006")]
    [InlineData("read", "AG1-PTH-004")]
    public void Other_failures_and_other_tools_get_no_next_step(string tool, string code) =>
        Assert.DoesNotContain("Next:", Catalog.Render(Failed(tool, code, "refused."), Result), StringComparison.Ordinal);

    private static ToolReceipt Failed(string tool, string code, string message)
    {
        using JsonDocument empty = JsonDocument.Parse("{}");
        return new ToolReceipt(tool, EffectCertainty.None, new ToolFailure(code, ErrorClass.Validation, message), null, [], empty.RootElement.Clone());
    }
}
