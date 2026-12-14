namespace Ag1.ToolHost.Execution;

/// <summary>One tool as it runs inside a tier.</summary>
internal interface ITool
{
    /// <summary>The tool's catalog name.</summary>
    string Name { get; }

    /// <summary>
    /// Runs the tool on the canonical argument bytes it was sent. A refusal is thrown as an
    /// <see cref="Ag1.Domain.Errors.Ag1Exception"/> or returned as a failed outcome when there is more to say than
    /// the error.
    /// </summary>
    ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken);
}
