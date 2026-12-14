using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Strength;

namespace Ag1.ToolHost.Tests.Strength;

/// <summary>
/// Where the strength check makes its changes and which it draws (2026-12-10): each operator of the list, nothing inside a string, a
/// template's text, a comment or a regular expression, and a draw that is the same for the same seed and another for another.
/// </summary>
public sealed class MutationSitesTests
{
    [Fact]
    public void Each_operator_is_changed_as_the_list_says_and_nothing_else_is()
    {
        const string Source = """
            export function f(a, b) {
              if (a === b && b !== 0) return a + b - 1.5;
              const s = "a < b" + `x ${a < b} y > z` + /a+b/.source; // a >= b
              return a > b || a <= b ? true : o.false - -b + 10n + 0x1F + 1e3 + i++;
            }
            """;

        string[] changed = [.. MutationSites.Find("src/f.js", Source).Select(mutation => After(mutation, Source))];

        string[] expected =
            [
                "if (!(a === b && b !== 0)) return a + b - 1.5;",
                "if (a !== b && b !== 0) return a + b - 1.5;",
                "if (a === b || b !== 0) return a + b - 1.5;",
                "if (a === b && b === 0) return a + b - 1.5;",
                "if (a === b && b !== 1) return a + b - 1.5;",
                "if (a === b && b !== 0) return a - b - 1.5;",
                "if (a === b && b !== 0) return a + b + 1.5;",
                "if (a === b && b !== 0) return a + b - 2.5;",
                "const s = \"a < b\" + `x ${a < b} y > z` - /a+b/.source; // a >= b",
                "const s = \"a < b\" + `x ${a >= b} y > z` + /a+b/.source; // a >= b",
                "const s = \"a < b\" - `x ${a < b} y > z` + /a+b/.source; // a >= b",
                "return a <= b || a <= b ? true : o.false - -b + 10n + 0x1F + 1e3 + i++;",
                "return a > b && a <= b ? true : o.false - -b + 10n + 0x1F + 1e3 + i++;",
                "return a > b || a > b ? true : o.false - -b + 10n + 0x1F + 1e3 + i++;",
                "return a > b || a <= b ? false : o.false - -b + 10n + 0x1F + 1e3 + i++;",
                "return a > b || a <= b ? true : o.false - -b - 10n + 0x1F + 1e3 + i++;",
                "return a > b || a <= b ? true : o.false - -b + 11n + 0x1F + 1e3 + i++;",
                "return a > b || a <= b ? true : o.false - -b + 10n - 0x1F + 1e3 + i++;",
                "return a > b || a <= b ? true : o.false - -b + 10n + 0x1F - 1e3 + i++;",
                "return a > b || a <= b ? true : o.false + -b + 10n + 0x1F + 1e3 + i++;",
                "return a > b || a <= b ? true : o.false - -b + 10n + 0x1F + 1e3 - i++;",
            ];

        Assert.Equal(Sorted(expected), Sorted(changed));
    }

    [Fact]
    public void A_change_names_its_line_and_shows_the_line_before_and_after()
    {
        const string Source = "const a = 1;\r\n\r\n    if (a\r\n  > 2) { run(); }\r\n";

        Mutation[] found = [.. MutationSites.Find("lib/a.mjs", Source)];
        Mutation negated = found.Single(static mutation => mutation.Edits.Count == 2);
        Mutation flipped = found.Single(mutation => string.Equals(mutation.Edits[0].Replacement, "<=", StringComparison.Ordinal));

        Assert.Equal((3, "if (a", "if (!(a"), (negated.Line, negated.Lines(Source).Before, negated.Lines(Source).After));
        Assert.Equal((4, "> 2) { run(); }", "<= 2) { run(); }"), (flipped.Line, flipped.Lines(Source).Before, flipped.Lines(Source).After));
        Assert.Equal("const a = 1;\r\n\r\n    if (!(a\r\n  > 2)) { run(); }\r\n", negated.Apply(Source));
    }

    [Fact]
    public void The_same_seed_draws_the_same_changes_and_another_seed_others()
    {
        IReadOnlyList<Mutation>[] files = [.. Enumerable.Range(0, 6).Select(static n => MutationSites.Find($"src/m{n}.js", Program(n)))];
        byte[] seed = SHA256.HashData("revision one"u8);

        IReadOnlyList<Mutation> first = MutationDraw.Draw(files, seed);
        IReadOnlyList<Mutation> again = MutationDraw.Draw([.. files.Reverse()], seed);
        IReadOnlyList<Mutation> other = MutationDraw.Draw(files, SHA256.HashData("revision two"u8));

        Assert.True(files.Sum(static file => file.Count) > 2 * MutationDraw.Most, "the fixture must offer more sites than one draw takes");
        Assert.Equal(MutationDraw.Most, first.Count);
        Assert.Equal(Keys(first), Keys(again));
        Assert.NotEqual(Keys(first), Keys(other));
        Assert.All(Enumerable.Range(0, 6), n => Assert.InRange(first.Count(mutation => string.Equals(mutation.Path, $"src/m{n}.js", StringComparison.Ordinal)), 6, 7));
    }

    [Fact]
    public void Every_site_is_drawn_when_there_are_fewer_than_the_most()
    {
        IReadOnlyList<Mutation>[] files = [MutationSites.Find("a.js", "x = a < b;"), MutationSites.Find("b.js", "y = 1 + c;")];

        Assert.Equal(3, MutationDraw.Draw(files, SHA256.HashData("any"u8)).Count);
    }

    [Theory]
    [InlineData("src/index.js", true)]
    [InlineData("lib/a.MJS", true)]
    [InlineData("a.cjs", true)]
    [InlineData("a.ts", false)]
    [InlineData("test/a.test.mjs", false)]
    [InlineData("src/__tests__/a.js", false)]
    [InlineData("src/a.spec.js", false)]
    [InlineData("dist/index.js", false)]
    [InlineData("packages/x/build/out.js", false)]
    [InlineData("coverage/lcov.js", false)]
    [InlineData("vitest.config.js", false)]
    [InlineData("src/build.js", true)]
    public void Only_javascript_outside_tests_configuration_and_outputs_is_changed(string path, bool eligible)
    {
        string[] node = ["**/*.test.*", "**/*.spec.*", "**/__tests__/**", "package.json", "**/package.json", "**/vitest.config.*"];
        PathGlob[] protect = [.. node.Select(static text => PathGlob.TryParse(text, out PathGlob? glob, out _) ? glob! : throw new InvalidOperationException(text))];

        Assert.Equal(eligible, StrengthSources.Eligible(path, protect));
    }

    [Theory]
    [InlineData("test/x-tests.mjs", false)]
    [InlineData("test/helpers.js", false)]
    [InlineData("tests/unit.mjs", false)]
    [InlineData("src/calc-test.js", false)]
    [InlineData("src/calc_test.js", false)]
    [InlineData("src/test-calc.js", false)]
    [InlineData("src/calc.js", true)]
    [InlineData("src/testing.js", true)]
    [InlineData("src/latest.js", true)]
    public void A_test_the_model_wrote_in_a_test_folder_or_named_as_one_is_never_changed_by_the_strength_check(string path, bool eligible)
    {
        // The node profile's protected globs as verifiers.json gives them since 2026-12-11 (the Kernel sends them with the check).
        string[] node =
        [
            "**/*.test.*", "**/*.spec.*", "**/__tests__/**", "package.json", "**/package.json", "**/jest.config.*", "**/vitest.config.*", "**/vitest.workspace.*",
            "**/.mocharc.*", "**/karma.conf.*", "**/playwright.config.*", "**/test/**", "**/tests/**", "**/*-test.*", "**/*-tests.*", "**/*_test.*", "**/test-*.*",
        ];
        PathGlob[] protect = [.. node.Select(static text => PathGlob.TryParse(text, out PathGlob? glob, out _) ? glob! : throw new InvalidOperationException(text))];

        Assert.Equal(eligible, StrengthSources.Eligible(path, protect));
    }

    private static string[] Sorted(string[] lines) => [.. lines.Select(static line => line.Trim()).Order(StringComparer.Ordinal)];

    private static string After(Mutation mutation, string source)
    {
        string changed = mutation.Apply(source);
        return changed.Split('\n')[mutation.Line - 1].Trim();
    }

    private static string[] Keys(IReadOnlyList<Mutation> drawn) => [.. drawn.Select(static mutation => $"{mutation.Path}@{mutation.Start}")];

    private static string Program(int n)
    {
        var text = new StringBuilder();
        for (int i = 0; i < 4; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"export function f{n}_{i}(a, b) {{ if (a > b && b !== {i}) {{ return a + b; }} return a < b || false; }}\n");
        }

        return text.ToString();
    }
}
