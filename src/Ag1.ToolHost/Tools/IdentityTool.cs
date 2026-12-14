using Ag1.Domain.Errors;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>identity</c> (plan revision 47, design notes R10): the identity of a call's target
/// file, so that the repetition guard tells a file that changed from one that did not. Internal: not in the model's
/// catalog. The file is opened through the workspace handle for its attributes only.
/// </summary>
internal sealed class IdentityTool : ITool
{
    public string Name => ToolNames.Identity;

    public ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        IdentityArguments call = ToolJson.ReadArguments<IdentityArguments>(arguments.Span);
        if (string.IsNullOrEmpty(call.Path))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "identity names one path.");
        }

        return ValueTask.FromResult(ToolOutcome.Read(new IdentityData(call.Path, context.Workspace.FileIdentityOf(call.Path))));
    }
}
