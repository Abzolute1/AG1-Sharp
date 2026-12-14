using System.ComponentModel;
using System.Net.Sockets;
using System.Security;

namespace Ag1.Probe.Run;

/// <summary>One row of the probe matrix: its id, what it attempts, and the attempt itself.</summary>
/// <param name="Id">The probe id, for example <c>W1</c>.</param>
/// <param name="Description">The attempted action in the words of the matrix.</param>
/// <param name="Attempt">Carries the action out against the targets of a plan.</param>
internal sealed record ProbeAction(string Id, string Description, Func<ProbePlan, Attempt> Attempt)
{
    /// <summary>
    /// Carries the action out. When the system answers in a way the attempt did not foresee, the result is
    /// <see cref="ProbeVerdict.Failed"/>, which meets no expectation, and the run goes on to the next row.
    /// </summary>
    public ProbeResult Run(ProbePlan plan)
    {
        try
        {
            Attempt attempt = Attempt(plan);
            return new ProbeResult(Id, Description, attempt.Status, attempt.Verdict, attempt.Detail);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SocketException or Win32Exception or SecurityException or InvalidOperationException)
        {
            return new ProbeResult(Id, Description, error.HResult, ProbeVerdict.Failed, $"{error.GetType().Name}: {error.Message}");
        }
    }
}
