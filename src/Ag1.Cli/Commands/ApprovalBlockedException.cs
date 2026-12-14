namespace Ag1.Cli.Commands;

/// <summary>
/// A host-control command was given where nobody can be asked (P3.4 contract 10, "blocked on approval in headless
/// mode"; revision 19, S-P3-28): the command changes nothing and exits 4.
/// </summary>
internal sealed class ApprovalBlockedException : Exception
{
    public ApprovalBlockedException()
    {
    }

    public ApprovalBlockedException(string message)
        : base(message)
    {
    }

    public ApprovalBlockedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
