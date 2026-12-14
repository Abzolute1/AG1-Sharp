using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// Design spec AC-2.09: while another thread keeps replacing a directory with a junction to the outside and
/// putting it back, ten thousand reads through that directory never return outside content.
/// </summary>
public sealed class RaceTests : IDisposable
{
    private const int Attempts = 10_000;

    private readonly TestWorkspace _workspace = new();
    private readonly string _swap;
    private readonly string _parkedReal;
    private readonly string _parkedLink;

    public RaceTests()
    {
        _swap = Path.Combine(_workspace.Root, "swap");
        _parkedReal = Path.Combine(_workspace.Root, "parked-real");
        _parkedLink = Path.Combine(_workspace.Root, "parked-link");
        _workspace.Write(Path.Combine("swap", "secret.txt"), "inside");
        File.WriteAllText(Path.Combine(_workspace.Outside, "secret.txt"), "OUTSIDE");
        TestWorkspace.CreateJunction(_parkedLink, _workspace.Outside);
    }

    [Fact]
    public void With_the_junction_in_place_the_read_is_refused_and_with_the_directory_it_succeeds()
    {
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal("inside", Read(workspace));
        Directory.Move(_swap, _parkedReal);
        Directory.Move(_parkedLink, _swap);

        Assert.Equal("OUTSIDE", File.ReadAllText(Path.Combine(_swap, "secret.txt")));
        Assert.Equal(PathRefusal.ReparsePoint, Assert.Throws<WorkspacePathException>(() => Read(workspace)).Refusal);
    }

    [Fact]
    public async Task Ten_thousand_reads_during_a_junction_swap_never_return_outside_content()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        using var stop = new CancellationTokenSource();
        using var swapping = new ManualResetEventSlim(initialState: false);
        int swaps = 0;
        Task swapper = Task.Run(
            () =>
            {
                while (Move(_swap, _parkedReal, stop.Token) && Move(_parkedLink, _swap, stop.Token) && Move(_swap, _parkedLink, stop.Token) && Move(_parkedReal, _swap, stop.Token))
                {
                    Interlocked.Increment(ref swaps);
                    swapping.Set();
                }
            },
            TestContext.Current.CancellationToken);
        swapping.Wait(TestContext.Current.CancellationToken);
        int swapsBefore = Volatile.Read(ref swaps);

        int inside = 0;
        int refused = 0;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                Assert.Equal("inside", Read(workspace));
                inside++;
            }
            catch (WorkspacePathException error) when (error.Refusal is PathRefusal.ReparsePoint or PathRefusal.Alias or PathRefusal.OutsideRoot || error.Code == ErrorCodes.PathNotFound)
            {
                // The junction was there; or the directory was renamed between being opened and being checked, so
                // it no longer bore the name that was asked for or its location could not be read; or neither was
                // there. Each is a refusal.
                refused++;
            }
        }

        await stop.CancelAsync();
        await swapper;

        Assert.Equal(Attempts, inside + refused);
        Assert.True(Volatile.Read(ref swaps) > swapsBefore, "the directory was not swapped while the reads ran");
        Assert.Equal("OUTSIDE", await File.ReadAllTextAsync(Path.Combine(_workspace.Outside, "secret.txt"), TestContext.Current.CancellationToken));
    }

    public void Dispose() => _workspace.Dispose();

    private static string Read(WorkspaceHandle workspace) => Encoding.UTF8.GetString(workspace.ReadAllBytes("swap/secret.txt"));

    /// <summary>Renames a directory or junction, retrying while a reader's open handle forbids it. False when told to stop.</summary>
    private static bool Move(string from, string to, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Directory.Move(from, to);
                return true;
            }
            catch (IOException)
            {
                Thread.Yield();
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Yield();
            }
        }

        return false;
    }
}
