namespace Ag1.Desktop.Presentation.Text;

/// <summary>What changed in a <see cref="MarkdownDocument"/>: every block from <see cref="First"/> on may differ.</summary>
/// <param name="first">The first block that changed.</param>
public sealed class MarkdownChangedEventArgs(int first) : EventArgs
{
    /// <summary>The first block that changed; the blocks before it are as they were.</summary>
    public int First { get; } = first;
}
