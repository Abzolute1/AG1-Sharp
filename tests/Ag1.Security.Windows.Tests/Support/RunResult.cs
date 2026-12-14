using Ag1.Domain.Containment;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>Everything a finished contained process left behind.</summary>
internal sealed record RunResult(LaunchReceipt Receipt, ContainedExit Exit, string Output, string Error)
{
    /// <summary>The lines of standard output, without line ends.</summary>
    public string[] Lines => Output.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
}
