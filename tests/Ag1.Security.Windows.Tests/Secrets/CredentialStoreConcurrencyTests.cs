using System.Security.Cryptography;
using Ag1.Security.Windows.Secrets;

namespace Ag1.Security.Windows.Tests.Secrets;

/// <summary>
/// The Credential Manager used from several threads of one process at once, as the Hosts of a test run and a Host's own requests use
/// it: every credential written stays until it is deleted, reads back at once, and is listed; every one deleted stays deleted (seen
/// 2026-12-10 on this machine: unserialized, about one in ten kept credentials was lost and deleted ones came back).
/// </summary>
public sealed class CredentialStoreConcurrencyTests : IDisposable
{
    private const int Threads = 6;
    private const int Rounds = 4;

    private readonly string _prefix = $"AG1Sharp.Test/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => WindowsVault.Forget(_prefix);

    [Fact]
    public async Task Credentials_written_and_deleted_from_many_threads_are_neither_lost_nor_brought_back()
    {
        byte[] value = "canary-concurrent-0123456789"u8.ToArray();
        int[] faults = await Task.WhenAll(Enumerable.Range(0, Threads).Select(thread => Task.Run(() => RunRounds(thread, value), Ct)));

        int kept = Enumerable.Range(0, Threads).SelectMany(thread => Enumerable.Range(0, Rounds).Select(round => $"{_prefix}/kept/{thread}-{round}")).Count(target => CredentialStore.Read(target) is not null);
        IReadOnlyList<string> back = CredentialStore.List($"{_prefix}/short/*");

        Assert.Equal((0, Threads * Rounds, 0), (faults.Sum(), kept, back.Count));
    }

    /// <summary>Each round keeps one credential and writes, reads, lists and deletes two others; answers how often one was not as written.</summary>
    private int RunRounds(int thread, byte[] value)
    {
        int faults = 0;
        for (int round = 0; round < Rounds; round++)
        {
            string shortLived = $"{_prefix}/short/{thread}-{round}";
            CredentialStore.Write($"{_prefix}/kept/{thread}-{round}", value);
            CredentialStore.Write(shortLived + "/a", value);
            CredentialStore.Write(shortLived + "/b", value);
            faults += CredentialStore.Read(shortLived + "/a") is null ? 1 : 0;
            faults += CredentialStore.Read(shortLived + "/b") is null ? 1 : 0;
            faults += CredentialStore.List(shortLived + "/*").Count == 2 ? 0 : 1;
            faults += CredentialStore.Delete(shortLived + "/a") ? 0 : 1;
            faults += CredentialStore.Delete(shortLived + "/b") ? 0 : 1;
        }

        return faults;
    }
}
