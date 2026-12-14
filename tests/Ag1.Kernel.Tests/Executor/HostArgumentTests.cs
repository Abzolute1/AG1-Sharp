using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Kernel.Execution;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// <c>preview</c> and <c>previewedSha256</c> are the Kernel's alone (2026-12-11): whatever arguments reach the point where the change is
/// sent, the tool host is told the state the dry run found, or nothing, and never runs a dry run in place of the change.
/// </summary>
public sealed class HostArgumentTests
{
    private static readonly string Expected = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("seen"));
    private static readonly string Found = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("changed by the shell"));
    private static readonly string Named = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("what the model named"));

    private static string? Sent(string arguments, string? dryRunFound)
    {
        TargetChange? previewed = dryRunFound is null ? null : new TargetChange("a.txt", ScriptedToolHost.DigestOf(dryRunFound), null);
        ReadOnlyMemory<byte>? sent = ToolCallRunner.HostArguments([], "edit", CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments)), previewed);
        return sent is { } bytes ? Encoding.UTF8.GetString(bytes.Span) : null;
    }

    private static string Edit(string extra) =>
        "{\"path\":\"a.txt\",\"expectedSha256\":\"" + Expected + "\"" + extra + ",\"edits\":[{\"oldText\":\"a\",\"newText\":\"b\"}]}";

    [Fact]
    public void A_previewedSha256_in_the_arguments_is_replaced_by_the_state_the_dry_run_found()
    {
        string sent = Sent(Edit(",\"previewedSha256\":\"" + Named + "\""), "changed by the shell")!;

        Assert.Contains("\"previewedSha256\":\"" + Found + "\"", sent, StringComparison.Ordinal);
        Assert.DoesNotContain(Named, sent, StringComparison.Ordinal);
    }

    [Fact]
    public void A_previewedSha256_in_the_arguments_is_taken_out_when_the_dry_run_found_the_expected_state()
    {
        string sent = Sent(Edit(",\"previewedSha256\":\"" + Named + "\""), "seen")!;

        Assert.DoesNotContain("previewedSha256", sent, StringComparison.Ordinal);
        Assert.Contains("\"expectedSha256\":\"" + Expected + "\"", sent, StringComparison.Ordinal);
    }

    [Fact]
    public void A_preview_in_the_arguments_never_reaches_the_change()
    {
        string sent = Sent(Edit(",\"preview\":true"), "seen")!;

        Assert.DoesNotContain("preview", sent, StringComparison.Ordinal);
    }

    [Fact]
    public void Arguments_without_either_go_as_they_are()
    {
        Assert.Null(Sent(Edit(string.Empty), "seen"));
        Assert.Null(Sent(Edit(string.Empty), dryRunFound: null));
    }
}
