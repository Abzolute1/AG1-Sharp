using Windows.Win32;
using Windows.Win32.Security.Credentials;

namespace Ag1.Probe;

/// <summary>
/// The canary credentials of the probe harness: made-up generic credentials whose target name begins with
/// <see cref="Prefix"/>. A harness removes its own; these are the ones a killed run left behind. Only credentials
/// with that prefix are ever asked for, so nothing else in the user's credential store is seen.
/// </summary>
internal static unsafe class CanaryCredentials
{
    /// <summary>What the target name of every canary credential begins with.</summary>
    public const string Prefix = "ag1s-canary";

    /// <summary>The target names of the canary credentials in the current user's credential store.</summary>
    public static IReadOnlyList<string> Find()
    {
        uint count;
        CREDENTIALW** credentials;
        fixed (char* filter = Prefix + "*")
        {
            if (!PInvoke.CredEnumerate(filter, default, &count, &credentials))
            {
                // ERROR_NOT_FOUND: there are none.
                return [];
            }
        }

        try
        {
            string[] targets = new string[count];
            for (uint index = 0; index < count; index++)
            {
                targets[index] = credentials[index]->TargetName.ToString();
            }

            return targets;
        }
        finally
        {
            PInvoke.CredFree(credentials);
        }
    }

    /// <summary>Deletes one canary credential; false when the system refused.</summary>
    public static bool Delete(string target)
    {
        fixed (char* name = target)
        {
            return PInvoke.CredDelete(name, CRED_TYPE.CRED_TYPE_GENERIC, 0);
        }
    }
}
