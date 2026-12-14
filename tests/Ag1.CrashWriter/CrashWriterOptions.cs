using System.Globalization;

namespace Ag1.CrashWriter;

/// <summary>The command line of the crash writer.</summary>
/// <param name="Directory">The journal directory.</param>
/// <param name="Seed">Selects the batch plan.</param>
/// <param name="Batches">How many batches to append; 0 means until the process is killed.</param>
/// <param name="ExitClean">Close the journal cleanly before exiting.</param>
/// <param name="ProbeLock">Only try to open the journal for writing and report whether it is locked.</param>
/// <param name="Unfinished">Leave every kind of unfinished work in the journal, then wait to be killed (AC-1.15).</param>
internal sealed record CrashWriterOptions(string Directory, int Seed, int Batches, bool ExitClean, bool ProbeLock, bool Unfinished)
{
    public const string Usage = "usage: Ag1.CrashWriter --dir <journal directory> [--seed <n>] [--batches <n>] [--exit-clean] [--probe-lock] [--unfinished]";

    /// <summary>Parses the arguments; null when they are not understood.</summary>
    public static CrashWriterOptions? Parse(string[] args)
    {
        string? directory = null;
        int seed = 1;
        int batches = 0;
        bool exitClean = false;
        bool probeLock = false;
        bool unfinished = false;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--dir" when index + 1 < args.Length:
                    directory = args[++index];
                    break;
                case "--seed" when index + 1 < args.Length && int.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedSeed):
                    seed = parsedSeed;
                    index++;
                    break;
                case "--batches" when index + 1 < args.Length && int.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedBatches):
                    batches = parsedBatches;
                    index++;
                    break;
                case "--exit-clean":
                    exitClean = true;
                    break;
                case "--probe-lock":
                    probeLock = true;
                    break;
                case "--unfinished":
                    unfinished = true;
                    break;
                default:
                    return null;
            }
        }

        return directory is null ? null : new CrashWriterOptions(directory, seed, batches, exitClean, probeLock, unfinished);
    }
}
