using SharpFuzz;

namespace Ag1.Fuzz.Runner;

/// <summary>
/// <c>ag1s-fuzz</c> (plan revision 69, design notes C4). <c>ag1s-fuzz instrument &lt;dir&gt;</c>
/// instruments the code under fuzz in a published copy; <c>ag1s-fuzz</c> with <c>AG1S_FUZZ_TARGET</c> naming a target
/// runs it under the libFuzzer driver, which starts it. A target's declared exception is an expected end; anything else
/// leaves the process, and the driver records the input as a crash.
/// </summary>
internal static class Program
{
    /// <summary>The variable that names the target to run.</summary>
    public const string TargetVariable = "AG1S_FUZZ_TARGET";

    /// <summary>The assemblies whose code the seven targets run, instrumented in place.</summary>
    public static readonly string[] Instrumented = ["Ag1.Domain.dll", "Ag1.Contracts.dll", "Ag1.Providers.dll", "Ag1.Mcp.dll"];

    private const int Usage = 2;

    public static int Main(string[] args)
    {
        if (args is ["instrument", string directory])
        {
            return Instrument(directory);
        }

        string? name = Environment.GetEnvironmentVariable(TargetVariable);
        FuzzTarget? target = Targets.All.FirstOrDefault(one => string.Equals(one.Name, name, StringComparison.Ordinal));
        if (args.Length != 0 || target is null)
        {
            Console.Error.WriteLine($"usage: ag1s-fuzz instrument <directory>, or ag1s-fuzz with {TargetVariable} set to one of: {string.Join(", ", Targets.All.Select(static one => one.Name))}");
            return Usage;
        }

        // The driver hands each input as a span that lives for the call, and the target may keep the memory, so it gets
        // a copy. Nothing here waits (AG1006: a callback is not Main): see RunEnd.
        Fuzzer.LibFuzzer.Run(span => RunEnd.Settle(target, RunEnd.Start(target, span.ToArray())));
        return 0;
    }

    private static int Instrument(string directory)
    {
        string[] missing = [.. Instrumented.Where(file => !File.Exists(Path.Combine(directory, file)))];
        if (missing.Length > 0)
        {
            Console.Error.WriteLine($"ag1s-fuzz: {directory} lacks {string.Join(", ", missing)}");
            return Usage;
        }

        foreach (string file in Instrumented)
        {
            Fuzzer.Instrument(Path.Combine(directory, file), static type => type.StartsWith("Ag1.", StringComparison.Ordinal), Options.Value);
            Console.WriteLine($"instrumented {file}");
        }

        return 0;
    }
}
