using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.ToolHosts;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// What the Host's client makes of the tool host's answer to <c>workspace.revision</c> and <c>workspace.manifest</c>
/// (plan revision 39, V6): an answer is taken; a refusal a revision or a manifest gives is raised with its own code,
/// so what refuses a certificate says why; anything else is <c>ToolHostFailed</c>.
/// </summary>
public sealed class SourceAnswerTests
{
    [Fact]
    public void An_answer_is_taken()
    {
        ToolHostConnection.RequireAnswer(new Envelope(EnvelopeKind.Response, 1, ToolHostMethods.WorkspaceManifest), "the manifest");
    }

    [Theory]
    [InlineData("AG1-TOL-017")]
    [InlineData("AG1-TOL-018")]
    [InlineData("AG1-TOL-002")]
    [InlineData("AG1-PTH-005")]
    [InlineData("AG1-PTH-007")]
    [InlineData("AG1-PTH-011")]
    public void A_refusal_of_the_revision_keeps_its_own_code_and_message(string code)
    {
        Envelope refusal = new(EnvelopeKind.Error, 1, Body: IpcBody.Encode(new ErrorBody(code, "The workspace's revision cannot be certified: why.")));

        ToolException raised = Assert.Throws<ToolException>(() => ToolHostConnection.RequireAnswer(refusal, "the workspace revision"));

        Assert.Equal((code, "The workspace's revision cannot be certified: why."), (raised.Code.Value, raised.Message));
    }

    [Fact]
    public void Any_other_answer_is_a_failure_of_the_tool_host()
    {
        Envelope other = new(EnvelopeKind.Error, 1, Body: IpcBody.Encode(new ErrorBody("AG1-IPC-001", "x")));
        Envelope odd = new(EnvelopeKind.Event, 1, ToolHostMethods.Output);

        Assert.Equal(ErrorCodes.ToolHostFailed, Assert.Throws<ToolException>(() => ToolHostConnection.RequireAnswer(other, "the manifest")).Code);
        Assert.Contains("(AG1-IPC-001)", Assert.Throws<ToolException>(() => ToolHostConnection.RequireAnswer(other, "the manifest")).Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ToolHostFailed, Assert.Throws<ToolException>(() => ToolHostConnection.RequireAnswer(odd, "the manifest")).Code);
    }
}
