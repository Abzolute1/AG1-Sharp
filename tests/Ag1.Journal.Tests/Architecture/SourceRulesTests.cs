using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Testing;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Architecture;

/// <summary>
/// Rules about the code base itself (AC-1.24, CO-3): the test-only journal switches live in the test library and no
/// production code refers to them; no test is skipped or sleeps on the wall clock; no production assembly has mutable
/// static state.
/// </summary>
public sealed partial class SourceRulesTests
{
    [Fact]
    public void The_test_only_journal_options_live_with_the_tests_and_the_journals_seams_are_internal()
    {
        // Revision 11 (S-P1-42): the switches are in the test library; the journal has only its seams (two, and since audit
        // J4 a third that is told before each projection rule runs), and none of them is public.
        Assert.Equal("Ag1.Testing", typeof(JournalTestOptions).Assembly.GetName().Name);
        Assert.True(typeof(Storage.IJournalLock).IsNotPublic);
        Assert.True(typeof(Writing.IRecoveryObserver).IsNotPublic);
        Assert.True(typeof(Writing.IAppendObserver).IsNotPublic);
        Assert.True(typeof(Writing.WriterSeams).IsNotPublic);
        Assert.Equal(
            ["Ag1.Journal.CrashTests", "Ag1.Journal.Tests", "Ag1.Testing"],
            typeof(SqliteJournal).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(static a => a.AssemblyName).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public void No_production_code_references_the_test_only_journal_options()
    {
        // AC-1.24: a reference of any kind, not only an assignment, fails the test.
        foreach (string file in SourceFiles("src"))
        {
            Assert.False(NamesTestOption().IsMatch(File.ReadAllText(file)), $"{file} refers to a test-only journal option");
        }
    }

    [Fact]
    public void Only_the_journal_itself_and_ag1s_journal_open_a_read_connection()
    {
        // P1.4 item 8 (revision 11, S-P1-21): the Host reads through the writer's reader, on the journal task (CO-6);
        // a process without a writer, such as ag1s-journal, reads and verifies on a connection of its own.
        string[] opening = [.. SourceFiles("src")
            .Where(static file => OpensReadConnection().IsMatch(File.ReadAllText(file)))
            .Select(static file => Path.GetRelativePath(RepositoryPaths.Root, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            [
                "src/Ag1.Journal/SqliteJournal.cs", "src/Ag1.Journal/Verification/JournalSalvager.cs", "src/Ag1.Journal/Verification/JournalVerifier.cs", "src/Ag1.Journal/Writing/TaskReadConnection.cs",
                "src/Ag1.JournalTool/DumpCommand.cs", "src/Ag1.JournalTool/SelfTestCommand.cs", "src/Ag1.JournalTool/StatsCommand.cs", "src/Ag1.JournalTool/VerifyCommand.cs",
            ],
            opening,
            StringComparer.Ordinal);
    }

    [Fact]
    public void No_test_is_skipped_or_sleeps_on_the_wall_clock()
    {
        // Two files hold these patterns as data: this one, and the tests of the gate's own source scanner.
        foreach (string file in SourceFiles("tests").Where(static file =>
                     !file.EndsWith("SourceRulesTests.cs", StringComparison.Ordinal) && !file.EndsWith("SourceScanTests.cs", StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(file);
            Assert.False(SkippedTest().IsMatch(text), $"{file} skips a test");
            Assert.False(WallClockWait().IsMatch(text), $"{file} waits on the wall clock");
        }
    }

    [Theory]
    [InlineData(typeof(Sha256Digest))]
    [InlineData(typeof(EventRegistry))]
    [InlineData(typeof(SqliteJournal))]
    public void Production_assemblies_have_no_mutable_static_state(Type anchor)
    {
        FieldInfo[] mutable = [.. anchor.Assembly.GetTypes()
            .Where(static type => !IsGenerated(type))
            .SelectMany(static type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(static field => !field.IsInitOnly && !field.IsLiteral && !IsGenerated(field))];

        Assert.True(mutable.Length == 0, "mutable static fields: " + string.Join(", ", mutable.Select(static f => $"{f.DeclaringType}.{f.Name}")));
    }

    private static bool IsGenerated(MemberInfo member) =>
        member.Name.Contains('<', StringComparison.Ordinal)
        || member.GetCustomAttribute<CompilerGeneratedAttribute>() is not null
        || member.GetCustomAttribute<System.CodeDom.Compiler.GeneratedCodeAttribute>() is not null
        || (member.DeclaringType is { } declaring && IsGenerated(declaring));

    private static IEnumerable<string> SourceFiles(string top) =>
        Directory.EnumerateFiles(Path.Combine(RepositoryPaths.Root, top), "*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    [GeneratedRegex(@"\b(?:JournalTestOptions|BypassLock|BeforeRecoveryCommit|BeforeApply)\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex NamesTestOption();

    [GeneratedRegex(@"\b(?:SqliteJournal\.OpenReader|SqliteJournal\.Verify|JournalDatabase\.OpenForRead)\s*\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex OpensReadConnection();

    [GeneratedRegex(@"\bSkip\s*=", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex SkippedTest();

    [GeneratedRegex(@"Thread\.Sleep\s*\(|Task\.Delay\s*\(|SpinWait\.SpinUntil\s*\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex WallClockWait();
}
