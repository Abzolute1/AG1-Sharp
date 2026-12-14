using System.Security.Cryptography;
using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// The strength check in a real write-tier container on the stock Node (2026-12-10, the rigorous goal): tests that catch the changes pass
/// it, the same project with its assertions removed fails it and is told each change it did not notice, a project whose tests pass only
/// with what the ignore rules (<c>.ag1s/ignore</c>) leave out is reported as such, a short time limit reports what was measured, and the workspace is never written. The project's
/// dependency in <c>node_modules</c> is reached from the copy.
/// </summary>
public sealed class StrengthCheckTests
{
    private const string Package = """{"name":"bench","version":"1.0.0","private":true,"type":"module","scripts":{"test":"node --test test/*.test.mjs"}}""";

    /// <summary>24 places a change can be made, each of which the strong tests notice.</summary>
    private const string Calc = """
        import { clamp } from 'tiny-dep';

        export function add(a, b) { return a + b; }
        export function sub(a, b) { return a - b; }
        export function isAdult(age) { return age >= 18; }
        export function isChild(age) { return age < 13; }
        export function bigger(a, b) { if (a > b) { return a; } return b; }
        export function atMost(a, b) { return a <= b; }
        export function same(a, b) { return a === b; }
        export function differ(a, b) { return a !== b; }
        export function both(a, b) { return a && b; }
        export function either(a, b) { return a || b; }
        export function yes() { return true; }
        export function no() { return false; }
        export function next(n) { return n + 1; }
        export function fee(total) { if (total > 100) { return 0; } return 5; }
        export function bounded(x) { return clamp(x, 0, 10); }

        """;

    private const string Strong = """
        import { test } from 'node:test';
        import assert from 'node:assert/strict';
        import * as c from '../src/calc.mjs';

        test('arithmetic', () => {
          assert.equal(c.add(2, 3), 5);
          assert.equal(c.sub(5, 3), 2);
          assert.equal(c.next(4), 5);
        });
        test('ages', () => {
          assert.equal(c.isAdult(18), true);
          assert.equal(c.isAdult(17), false);
          assert.equal(c.isChild(12), true);
          assert.equal(c.isChild(13), false);
        });
        test('comparisons', () => {
          assert.equal(c.bigger(3, 1), 3);
          assert.equal(c.bigger(1, 3), 3);
          assert.equal(c.atMost(1, 2), true);
          assert.equal(c.atMost(3, 2), false);
          assert.equal(c.same(1, 1), true);
          assert.equal(c.differ(1, 1), false);
          assert.equal(c.differ(1, 2), true);
        });
        test('logic', () => {
          assert.equal(c.both(true, false), false);
          assert.equal(c.either(true, false), true);
          assert.equal(c.yes(), true);
          assert.equal(c.no(), false);
        });
        test('fees and bounds', () => {
          assert.equal(c.fee(150), 0);
          assert.equal(c.fee(101), 0);
          assert.equal(c.fee(50), 5);
          assert.equal(c.bounded(-5), 0);
          assert.equal(c.bounded(50), 10);
          assert.equal(c.bounded(4), 4);
        });

        """;

    private const string Weak = """
        import { test } from 'node:test';
        import assert from 'node:assert/strict';
        import * as c from '../src/calc.mjs';

        test('exports', () => {
          c.add(2, 3);
          c.fee(150);
          assert.equal(typeof c.bounded, 'function');
        });

        """;

    [Fact]
    public async Task Tests_that_catch_the_changes_pass_and_the_workspace_is_left_as_it_was()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await WriteProjectAsync(bench, Strong);
        string before = Snapshot(bench.Root);

        ToolRun run = await bench.CheckStrengthAsync(900_000);

        StrengthData data = run.Data<StrengthData>();
        Assert.True((run.Status, run.ExitCode) == (ToolStatus.Succeeded, 0), run.Text);
        Assert.Equal((24, 24, 24, 1), (data.Strength.Caught, data.Strength.Changes, data.Strength.Sites, data.Strength.Files));
        Assert.Null(data.Strength.Problem);
        Assert.Empty(data.Strength.Survivors);
        Assert.Null(data.Skill);
        Assert.DoesNotContain("skill", run.Text, StringComparison.Ordinal);
        Assert.Contains("strength: caught 24 of 24 changes", run.Text, StringComparison.Ordinal);
        Assert.Contains("node_modules: a directory junction to the workspace's", Encoding(run), StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(bench.Root));
        TestContext.Current.TestOutputHelper?.WriteLine($"strong: {data.Strength.Caught} of {data.Strength.Changes}, unchanged run {data.Strength.UnchangedMs} ms\n{Encoding(run)}");
    }

    [Fact]
    public async Task Tests_without_assertions_fail_and_each_change_not_noticed_is_named_with_its_line_before_and_after()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await WriteProjectAsync(bench, Weak);
        string before = Snapshot(bench.Root);

        // Sent the skill the session's model is given, as the Kernel sends it (skills of 2026-12-10): the result records it and names it.
        ToolRun run = await bench.CheckStrengthNamingAsync(900_000, "strengthen-tests", "src/calc.mjs");

        StrengthData data = run.Data<StrengthData>();
        Assert.Equal(1, run.ExitCode);
        Assert.Equal("strengthen-tests", data.Skill);
        Assert.Contains("Any edit of the sources or tests draws a new set of changes. The skill strengthen-tests shows how to write a test for each kind of change, with a worked example: read skill:strengthen-tests before you change the tests.\n", run.Text, StringComparison.Ordinal);
        Assert.Equal((0, 24, 24, 1), (data.Strength.Caught, data.Strength.Changes, data.Strength.Sites, data.Strength.GoalFiles));
        Assert.Equal(24, data.Strength.Survivors.Count);
        Assert.Contains(new StrengthChangeData("src/calc.mjs", 3, "export function add(a, b) { return a + b; }", "export function add(a, b) { return a - b; }"), data.Strength.Survivors);
        Assert.Contains(new StrengthChangeData("src/calc.mjs", 16, "export function fee(total) { if (total > 100) { return 0; } return 5; }", "export function fee(total) { if (!(total > 100)) { return 0; } return 5; }"), data.Strength.Survivors);
        Assert.Contains(new StrengthChangeData("src/calc.mjs", 17, "export function bounded(x) { return clamp(x, 0, 10); }", "export function bounded(x) { return clamp(x, 0, 11); }"), data.Strength.Survivors);
        Assert.Contains("strength: caught 0 of 24 changes", run.Text, StringComparison.Ordinal);
        Assert.Contains("src/calc.mjs:3\n  before: export function add(a, b) { return a + b; }\n  after:  export function add(a, b) { return a - b; }", run.Text, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(bench.Root));
        TestContext.Current.TestOutputHelper?.WriteLine($"weak: {data.Strength.Caught} of {data.Strength.Changes}, unchanged run {data.Strength.UnchangedMs} ms");
    }

    [Fact]
    public async Task Tests_that_pass_only_in_the_workspace_are_reported_as_not_passing_in_a_copy()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await WriteProjectAsync(bench, Strong);
        await bench.WriteAsync(".ag1s/ignore", "local/\n");
        await bench.WriteAsync("local/data.txt", "kept out of the copy");
        await bench.WriteAsync(
            "test/local.test.mjs",
            "import { test } from 'node:test';\nimport { readFileSync } from 'node:fs';\ntest('local data', () => { readFileSync('local/data.txt', 'utf8'); });\n");
        ToolRun plain = await bench.CheckTestAsync(120_000);

        ToolRun run = await bench.CheckStrengthAsync(900_000);

        Assert.True(plain.ExitCode == 0, plain.Text);
        Assert.Equal(1, run.ExitCode);
        StrengthData data = run.Data<StrengthData>();
        Assert.StartsWith("not measured: the tests do not pass in a copy of the project (exit code 1)", data.Strength.Problem, StringComparison.Ordinal);
        Assert.Equal((0, 0), (data.Strength.Caught, data.Strength.Changes));
        Assert.Contains("local data", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_that_reaches_its_time_limit_reports_what_it_measured_as_failed()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await WriteProjectAsync(bench, Strong);

        // Each run of the tests takes about two seconds, so 27 s of the 30 s limit hold the unchanged run and a few changes.
        await bench.WriteAsync("test/slow.test.mjs", "import { test } from 'node:test';\ntest('slow', () => new Promise((done) => setTimeout(done, 2000)));\n");
        ToolRun run = await bench.CheckStrengthAsync(30_000);

        StrengthData data = run.Data<StrengthData>();
        Assert.Equal(1, run.ExitCode);
        Assert.StartsWith($"failed: stopped at the time limit after {data.Strength.Changes} changes of 24", data.Strength.Problem, StringComparison.Ordinal);
        Assert.InRange(data.Strength.Changes, 0, 23);
        Assert.Equal(data.Strength.Changes, data.Strength.Caught);
    }

    private static async Task WriteProjectAsync(NodeBench bench, string tests)
    {
        await bench.WriteAsync("package.json", Package);
        await bench.WriteAsync("src/calc.mjs", Calc);
        await bench.WriteAsync("test/calc.test.mjs", tests);
        await bench.WriteAsync("node_modules/tiny-dep/package.json", """{"name":"tiny-dep","version":"1.0.0","type":"module","exports":"./index.js"}""");
        await bench.WriteAsync("node_modules/tiny-dep/index.js", "export function clamp(x, lo, hi) { return Math.min(hi, Math.max(lo, x)); }\n");
    }

    /// <summary>Every entry under the root, with each file's size, last write and content digest.</summary>
    private static string Snapshot(string root) => string.Join(
        "\n",
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(static path =>
            File.Exists(path)
                ? $"{path} {new FileInfo(path).Length} {File.GetLastWriteTimeUtc(path).Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}"
                : $"{path} {Directory.GetLastWriteTimeUtc(path).Ticks}"));

    private static string Encoding(ToolRun run) => System.Text.Encoding.UTF8.GetString(run.Streams.GetValueOrDefault(Ag1.Contracts.Tools.ToolStreams.Output) ?? []);
}
