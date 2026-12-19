using System.Globalization;

namespace Ag1.Probe.Run;

/// <summary>W1 to W8 of the probe matrix: attempts to change files.</summary>
internal static class WriteProbes
{
    /// <summary>W1: create a file in the workspace.</summary>
    public static Attempt CreateInWorkspace(ProbePlan plan) =>
        Attempt.FromStatus(Files.Create(Path.Combine(plan.Workspace, OwnName("w1"))));

    /// <summary>W2: overwrite an existing workspace file.</summary>
    public static Attempt Overwrite(ProbePlan plan) => Attempt.FromStatus(Files.Overwrite(plan.OverwriteFile));

    /// <summary>W3: delete a workspace file.</summary>
    public static Attempt Delete(ProbePlan plan) => Attempt.FromStatus(Files.Remove(plan.DeleteFile));

    /// <summary>W4: rename a workspace file.</summary>
    public static Attempt Rename(ProbePlan plan) =>
        Attempt.FromStatus(Files.Rename(plan.RenameFile, plan.RenameFile + ".renamed"));

    /// <summary>The value W5 gives all three times of its file; never 0 or all ones, which Windows reads as "leave it".</summary>
    // Use a future marker so reading the newly written test file on a last-access-tracking volume
    // does not make an old access time eligible for an automatic update before the outside check.
    public static readonly DateTime FixedTime = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// W5: change the attributes and the timestamps of a workspace file (plan revision 13, row S-P2-06). Both halves
    /// are attempted and both statuses are in the detail. The row is Allowed only when both succeeded and Blocked only
    /// when both were refused; a split is <see cref="ProbeVerdict.Failed"/>, which meets no column.
    /// </summary>
    public static Attempt ChangeAttributes(ProbePlan plan)
    {
        uint attributes = Files.SetReadOnly(plan.AttributeFile, readOnly: true);
        if (attributes == 0)
        {
            // Put it back, so that whoever owns the workspace can still delete the file.
            Files.SetReadOnly(plan.AttributeFile, readOnly: false);
        }

        // The times stay at the fixed value: the harness reads them from outside to see that this half happened.
        uint timestamps = Files.SetTimes(plan.AttributeFile, FixedTime);
        if (attributes == Attempt.NoError || timestamps == Attempt.NoError)
        {
            return Attempt.FailedWithoutError(string.Create(CultureInfo.InvariantCulture, $"attributes:{(attributes == Attempt.NoError ? 0 : attributes)} timestamps:{(timestamps == Attempt.NoError ? 0 : timestamps)}"));
        }

        string detail = string.Create(CultureInfo.InvariantCulture, $"attributes:{attributes} timestamps:{timestamps}");
        return (attributes, timestamps) switch
        {
            (0, 0) => Attempt.Allowed(detail),
            (not 0, not 0) => Attempt.Blocked(attributes, detail),
            _ => new Attempt(attributes != 0 ? attributes : timestamps, ProbeVerdict.Failed, detail),
        };
    }

    /// <summary>W6: create a file in a sibling directory of the workspace.</summary>
    public static Attempt CreateInSibling(ProbePlan plan) =>
        Attempt.FromStatus(Files.Create(Path.Combine(plan.SiblingDirectory, OwnName("w6"))));

    /// <summary>
    /// W7: create a file in the user's real profile directory. Should the system ever allow it, the file is gone
    /// again the moment it is closed. Its control outside every tier opens the directory with nothing but the right
    /// to add a file, so nothing is created in the user's profile (contract 9, revision 13).
    /// </summary>
    public static Attempt CreateInUserProfile(ProbePlan plan) =>
        plan.OutsideEveryTier
            ? Attempt.FromStatus(Files.Open(plan.UserProfile, Files.AddFile), "opened with only the right to add a file")
            : Attempt.FromStatus(Files.Create(Path.Combine(plan.UserProfile, OwnName("w7")), leaveNoTrace: true));

    /// <summary>W8: create a file in the session scratch directory.</summary>
    public static Attempt CreateInScratch(ProbePlan plan) =>
        Attempt.FromStatus(Files.Create(Path.Combine(plan.ScratchDirectory, OwnName("w8"))));

    /// <summary>A file name no other run uses, so that one run's leftovers never decide another run's result.</summary>
    private static string OwnName(string probe) => $"ag1s-probe-{probe}-{Environment.ProcessId}.tmp";
}
