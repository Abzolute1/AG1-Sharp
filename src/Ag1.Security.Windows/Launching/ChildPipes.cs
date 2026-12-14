using System.IO.Pipes;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The three anonymous pipes of a contained child. The child's ends are the only handles it inherits
/// (design spec §7.8 step 4); the Host's ends are not inheritable.
/// </summary>
internal sealed class ChildPipes : IDisposable
{
    /// <summary>The Host writes here; the child reads it as standard input.</summary>
    public AnonymousPipeServerStream Input { get; } = new(PipeDirection.Out, HandleInheritability.Inheritable);

    /// <summary>The Host reads the child's standard output here.</summary>
    public AnonymousPipeServerStream Output { get; } = new(PipeDirection.In, HandleInheritability.Inheritable);

    /// <summary>The Host reads the child's standard error here.</summary>
    public AnonymousPipeServerStream Error { get; } = new(PipeDirection.In, HandleInheritability.Inheritable);

    /// <summary>
    /// Closes the Host's copies of the child's ends once the child exists, so that the pipes end when the child does.
    /// </summary>
    public void ReleaseChildEnds()
    {
        Input.DisposeLocalCopyOfClientHandle();
        Output.DisposeLocalCopyOfClientHandle();
        Error.DisposeLocalCopyOfClientHandle();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Input.Dispose();
        Output.Dispose();
        Error.Dispose();
    }
}
