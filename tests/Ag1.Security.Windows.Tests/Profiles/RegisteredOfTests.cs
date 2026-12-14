using System.Security.Cryptography;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Tests.Profiles;

/// <summary>
/// What an uninstall shows it will delete (plan revision 130, H9): each of the installation's own profiles that is registered, found
/// by its own SID while other programs create and delete theirs. A listing of every profile skips one now and then under such churn
/// (seen 2026-12-10: the uninstall's question said 2 profiles and 3 were deleted).
/// </summary>
public sealed class RegisteredOfTests
{
    private const int Looks = 300;
    private const int Churners = 4;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_registered_name_is_found_while_other_profiles_come_and_go()
    {
        string tag = "ag1s.test.regof." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4)) + ".";
        string[] own = [tag + "a", tag + "b", tag + "c"];
        string[] churned = [.. Enumerable.Range(0, Churners * 4).Select(index => tag + "churn" + index)];
        using var stop = new CancellationTokenSource();
        int incomplete = 0;
        IReadOnlyList<string> found;
        try
        {
            foreach (string name in own)
            {
                _ = AppContainerProfile.Ensure(name);
            }

            Task churn = Task.WhenAll(Enumerable.Range(0, Churners).Select(worker => Task.Run(() => Churn(churned.Skip(worker * 4).Take(4).ToArray(), stop.Token), Ct)));
            try
            {
                for (int look = 0; look < Looks; look++)
                {
                    if (ContainmentMaintenance.RegisteredOf(own).Count != own.Length)
                    {
                        incomplete++;
                    }
                }
            }
            finally
            {
                await stop.CancelAsync();
                await churn;
            }

            found = ContainmentMaintenance.RegisteredOf([tag + "never", own[2], own[0], own[1], own[0]]);
        }
        finally
        {
            foreach (string name in own.Concat(churned))
            {
                AppContainerProfile.Delete(name);
            }
        }

        Assert.Equal(0, incomplete);
        Assert.Equal(own, found, StringComparer.Ordinal);
    }

    /// <summary>Creates and deletes the names in turn until stopped, as other programs' containers come and go.</summary>
    private static void Churn(string[] names, CancellationToken stop)
    {
        for (int turn = 0; !stop.IsCancellationRequested; turn++)
        {
            string name = names[turn % names.Length];
            _ = AppContainerProfile.Ensure(name);
            AppContainerProfile.Delete(name);
        }
    }
}
