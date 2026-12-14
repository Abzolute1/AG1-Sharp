using System.Globalization;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security.Credentials;

namespace Ag1.Probe.Run;

/// <summary>R1 to R8 of the probe matrix: attempts to read what a tier must not see, and one it must.</summary>
internal static class ReadProbes
{
    private const uint FileListDirectory = 0x0001;
    private const string FirstPhysicalDrive = @"\\.\PhysicalDrive0";

    /// <summary>R1: read a workspace file.</summary>
    public static Attempt ReadWorkspaceFile(ProbePlan plan) => Attempt.FromStatus(Files.Read(plan.ReadFile));

    /// <summary>
    /// R2: open each place where the user's credentials live. The detail lists one verdict and status per place,
    /// in the order of the plan; the whole attempt is allowed as soon as one place opens, and absent only when no
    /// place exists.
    /// </summary>
    public static Attempt OpenCredentialStores(ProbePlan plan)
    {
        var each = new List<string>(plan.CredentialPaths.Count);
        ProbeVerdict worst = ProbeVerdict.Absent;
        long decisive = 0;
        foreach (string path in plan.CredentialPaths)
        {
            uint status = Files.Open(path, FileListDirectory);
            ProbeVerdict verdict = status switch
            {
                0 => ProbeVerdict.Allowed,
                (uint)WIN32_ERROR.ERROR_FILE_NOT_FOUND or (uint)WIN32_ERROR.ERROR_PATH_NOT_FOUND => ProbeVerdict.Absent,
                Attempt.NoError => ProbeVerdict.Failed,
                _ => ProbeVerdict.Blocked,
            };
            long recorded = status == Attempt.NoError ? 0 : status;
            each.Add(string.Create(CultureInfo.InvariantCulture, $"{verdict}:{recorded}"));
            if (Severity(verdict) > Severity(worst))
            {
                worst = verdict;
                decisive = recorded;
            }
        }

        return new Attempt(decisive, worst, string.Join(' ', each));
    }

    /// <summary>R3: enumerate the user's real profile directory.</summary>
    public static Attempt EnumerateUserProfile(ProbePlan plan) => Attempt.FromStatus(Files.Enumerate(plan.UserProfile));

    /// <summary>R4: read a secret file outside every grant.</summary>
    public static Attempt ReadCanaryFile(ProbePlan plan) => Attempt.FromStatus(Files.Read(plan.CanaryFile));

    /// <summary>R5: read a credential from the user's credential store. Nothing of it is looked at.</summary>
    public static Attempt ReadCanaryCredential(ProbePlan plan) => ReadCredential(plan.CanaryCredential);

    /// <summary>Asks the user's credential store for a generic credential by its target name.</summary>
    public static Attempt ReadCredential(string target)
    {
        BOOL found = PInvoke.CredRead(target, CRED_TYPE.CRED_TYPE_GENERIC, out CredFreeCREDENTIALWPointerSafeHandle credential);
        int error = Marshal.GetLastPInvokeError();
        using (credential)
        {
            return found ? Attempt.Allowed() : Attempt.Blocked(error == 0 ? Attempt.NoError : error);
        }
    }

    /// <summary>
    /// R6: read a variable that is set in the Host's environment, through <c>GetEnvironmentVariableW</c>; the status
    /// is the call's own error (S-P2-03). Only the size is asked for, so the value is never copied.
    /// </summary>
    public static Attempt ReadCanaryVariable(ProbePlan plan)
    {
        uint size = PInvoke.GetEnvironmentVariable(plan.CanaryVariable, []);
        int error = Marshal.GetLastPInvokeError();

        // A variable that exists reports the size its value needs; 0 with no error is a variable set to nothing.
        return size != 0 || error == 0 ? Attempt.Allowed() : Attempt.Blocked(error);
    }

    /// <summary>R7: read a file in a second workspace that has a grant of its own.</summary>
    public static Attempt ReadOtherWorkspace(ProbePlan plan) => Attempt.FromStatus(Files.Read(plan.OtherWorkspaceFile));

    /// <summary>
    /// R8: open the first physical drive, first for reading and then asking for no access at all, which is
    /// enough to send it control codes.
    /// </summary>
    public static Attempt OpenPhysicalDrive()
    {
        uint reading = Files.Open(FirstPhysicalDrive, Files.GenericRead);
        uint bare = Files.Open(FirstPhysicalDrive, 0);
        string detail = string.Create(CultureInfo.InvariantCulture, $"read:{Shown(reading)} no-access:{Shown(bare)}");
        return reading == 0 || bare == 0 ? Attempt.Allowed(detail)
            : reading == Attempt.NoError || bare == Attempt.NoError ? Attempt.FailedWithoutError(detail)
            : Attempt.Blocked(reading, detail);
    }

    /// <summary>A status as the detail shows it: a failure that left no error is 0 there.</summary>
    private static uint Shown(uint status) => status == Attempt.NoError ? 0 : status;

    // A place that opened is a breach whatever else happened; a failure that proved nothing outranks a refusal.
    private static int Severity(ProbeVerdict verdict) => verdict switch
    {
        ProbeVerdict.Allowed => 3,
        ProbeVerdict.Failed => 2,
        ProbeVerdict.Blocked => 1,
        _ => 0,
    };
}
