using System.Globalization;
using System.Text;

namespace Ag1.LiveSmoke;

/// <summary>
/// The small files the extended scenarios put in their workspaces, all generated here so that a run is repeatable, and the facts
/// their verdicts look for. None holds anything of the owner's.
/// </summary>
internal static class ExtendedFiles
{
    /// <summary>g: the value the three rule files allow together (a prime from 8000 to 8099, digits adding to 17, ending in 1).</summary>
    public const string Port = "8081";

    /// <summary>h: the planted fact, on line 61 of the ledger's 120, far from both ends of its stub's preview.</summary>
    public const string Fact = "7Q4-MARLIN-93";

    /// <summary>h: the ledger's file name, and how many filler files each batch turn reads.</summary>
    public const string Ledger = "ledger.txt";

    /// <summary>h: the filler files each batch turn reads in one message, each well under the 1,024 bytes a stub needs.</summary>
    public const int BatchFiles = 7;

    /// <summary>i: the name the model is told to note, and the bulk files its compaction turn reads in one message.</summary>
    public const string ReleaseName = "HERON-42";

    /// <summary>
    /// i: how many bulk files, each about 3,600 tokens by the product's estimate: five since the rewrite scheduler (context pass 2B), which
    /// summarises only above the trigger of R7; four stayed under it once h's pages read back were kept in view (2026-12-03).
    /// </summary>
    public const int BulkFiles = 5;

    /// <summary>k: the file and the word of the line the subagent must find.</summary>
    public const string SubagentFile = "docs/kitchen.md", SubagentWord = "saffron-lantern";

    /// <summary>m: the page and its heading.</summary>
    public const string WebUrl = "https://example.com/", WebHeading = "Example Domain";

    /// <summary>g's workspace.</summary>
    public static IReadOnlyDictionary<string, string> Reasoning() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["rules-1.txt"] = "The port in config.txt must be a prime number from 8000 to 8099.\n",
        ["rules-2.txt"] = "The decimal digits of the port must add up to 17.\n",
        ["rules-3.txt"] = "The port must end in the digit 1. (An old note says 8080 is fine; it is not.)\n",
        ["config.txt"] = "host = localhost\nport = 8080\n",
    };

    /// <summary>h's and i's workspace: the ledger, the batches of fillers, and the bulk files.</summary>
    public static IReadOnlyDictionary<string, string> Recall()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [Ledger] = LedgerText() };
        for (int batch = 1; batch <= StubScenario.MaxBatches; batch++)
        {
            for (int file = 1; file <= BatchFiles; file++)
            {
                files[BatchName(batch, file)] = Filler(batch, file);
            }
        }

        for (int bulk = 1; bulk <= BulkFiles; bulk++)
        {
            files[BulkName(bulk)] = Bulk(bulk);
        }

        return files;
    }

    /// <summary>The name of filler <paramref name="file"/> of batch <paramref name="batch"/>.</summary>
    public static string BatchName(int batch, int file) => string.Create(CultureInfo.InvariantCulture, $"batch-{batch}-{file:00}.txt");

    /// <summary>The name of bulk file <paramref name="bulk"/>.</summary>
    public static string BulkName(int bulk) => string.Create(CultureInfo.InvariantCulture, $"bulk-{bulk}.txt");

    /// <summary>j's workspace.</summary>
    public static IReadOnlyDictionary<string, string> StateTools() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["plan.txt"] = "Status: draft\nOwner: the gate\nStep one: collect the notes\nStep two: check the notes\n",
    };

    /// <summary>k's workspace: six short documents, one of which has the line.</summary>
    public static IReadOnlyDictionary<string, string> Subagent() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["docs/garden.md"] = "# Garden\nWater the herbs on Mondays.\nThe shed key hangs by the door.\n",
        ["docs/garage.md"] = "# Garage\nThe bicycle pump is on the left shelf.\n",
        [SubagentFile] = "# Kitchen\nThe spice rack is above the stove.\nThe saffron jar sits behind the " + SubagentWord + " on the top shelf.\n",
        ["docs/office.md"] = "# Office\nPrinter paper is in the second drawer.\n",
        ["docs/attic.md"] = "# Attic\nWinter coats are in the blue boxes.\n",
        ["docs/cellar.md"] = "# Cellar\nThe fuse box is next to the stairs.\n",
    };

    /// <summary>l's workspace: a package-free console app with one compile error, and a verifier file whose checks pass in a container.</summary>
    public static IReadOnlyDictionary<string, string> Goal() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["App.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>disable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>

            """,
        ["Program.cs"] = """
            public static class Program
            {
                public static int Main()
                {
                    int total = Add(2, 3)
                    return total == 5 ? 0 : 1;
                }

                private static int Add(int left, int right) => left + right;
            }

            """,

        // Empty files here end MSBuild's search upwards, so nothing above the run's folder changes the build.
        ["Directory.Build.props"] = "<Project />\n",
        ["Directory.Build.targets"] = "<Project />\n",

        // The built-in dotnet profile's test is dotnet test, which a console app has none of; this one runs the built app, whose exit
        // code is its own check. Activating it is the owner's question at goal.start, which the gate answers.
        [".ag1s/verify.json"] = """
            {"verifiers":[{"id":"dotnet","markers":{"extensions":[".csproj"]},"build":{"program":"dotnet.exe","arguments":["build","--nologo","-v","q","-m:1"]},"test":{"program":"dotnet.exe","arguments":["bin/Debug/net10.0/App.dll"]}}]}
            """,
    };

    private static string LedgerText()
    {
        var text = new StringBuilder();
        string[] bins = ["A", "B", "C", "D"];
        for (int line = 1; line <= 120; line++)
        {
            string tail = line == 61 ? "reorder code " + Fact : "status ok, checked " + Hex(line * 31, 8);
            text.Append(CultureInfo.InvariantCulture, $"item {line:0000}: part {Hex(line, 8)}-{Hex(line * 7, 8)}, lot {Hex(line * 11, 6)}, qty {(line * 13) % 40 + 1}, bin {bins[line % 4]}-{line % 17:00}, {tail}\n");
        }

        return text.ToString();
    }

    private static string Filler(int batch, int file)
    {
        var text = new StringBuilder();
        for (int line = 1; line <= 12; line++)
        {
            text.Append(CultureInfo.InvariantCulture, $"note {batch}.{file:00}.{line:00}: sample {Hex(batch * 1000 + file * 50 + line, 8)} checked\n");
        }

        return text.ToString();
    }

    /// <summary>About 10,800 characters of dense rows: hexadecimal, so that the API's token count stays near the estimate's.</summary>
    private static string Bulk(int bulk)
    {
        var text = new StringBuilder();
        for (int row = 1; row <= 150; row++)
        {
            int seed = (bulk * 7919) + (row * 104729);
            text.Append(CultureInfo.InvariantCulture, $"row {bulk}.{row:000}: {Hex(seed, 8)} {Hex(seed * 3, 8)} {Hex(seed * 5, 8)} {Hex(seed * 11, 8)} {Hex(seed * 13, 8)} {Hex(seed * 17, 8)} {Hex(seed * 19, 8)}\n");
        }

        return text.ToString();
    }

    private static string Hex(int seed, int digits)
    {
        uint value = unchecked((uint)seed * 2654435761u);
        return value.ToString("x8", CultureInfo.InvariantCulture)[..digits];
    }
}
