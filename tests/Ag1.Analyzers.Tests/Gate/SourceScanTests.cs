using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>The text scan of design spec §10.1 and P1.10.</summary>
public sealed class SourceScanTests
{
    // The markers are assembled here so this file does not itself contain them.
    private const string Unfinished = "TO" + "DO";
    private const string Workaround = "HA" + "CK";
    private const string NotDone = "NotImplemented" + "Exception";

    [Fact]
    public void A_clean_file_has_no_violations()
    {
        Assert.Empty(Scan("src/Ag1.Domain/Good.cs", """
            namespace Ag1.Domain;

            /// <summary>Fine.</summary>
            public sealed class Good
            {
                private const string Text = "a { brace in a string, a // comment-looking string, and #region too";

                // A comment with a { brace and the word partial class.
                public int Value => 1;
            }
            """));
    }

    [Fact]
    public void A_file_over_six_hundred_lines_is_reported()
    {
        string longFile = "namespace N;\n" + string.Concat(Enumerable.Repeat("// line\n", 600));

        Assert.Contains(Scan("src/Ag1.Domain/Long.cs", longFile), static v => v.Contains("601 lines", StringComparison.Ordinal));
        Assert.Empty(Scan("src/Ag1.Domain/Limit.cs", "namespace N;\n" + string.Concat(Enumerable.Repeat("// line\n", 599))));
    }

    [Fact]
    public void A_type_over_four_hundred_lines_is_reported()
    {
        string body = string.Concat(Enumerable.Repeat("    public int P { get; set; }\n", 400));
        string big = "namespace N;\n\npublic sealed class Big\n{\n" + body + "}\n";

        Assert.Contains(Scan("src/Ag1.Domain/Big.cs", big), static v => v.Contains("type Big is 403 lines", StringComparison.Ordinal));
    }

    [Fact]
    public void Unfinished_work_markers_are_reported_even_in_comments()
    {
        Assert.Contains(Scan("src/Ag1.Domain/A.cs", $"namespace N;\n// {Unfinished}: later\npublic sealed class A {{ }}\n"), static v => v.Contains(Unfinished, StringComparison.Ordinal));
        Assert.Contains(Scan("src/Ag1.Domain/B.cs", $"namespace N;\n// {Workaround}\npublic sealed class B {{ }}\n"), static v => v.Contains(Workaround, StringComparison.Ordinal));
        Assert.Contains(Scan("src/Ag1.Domain/C.cs", $"namespace N;\npublic sealed class C {{ void M() => throw new System.{NotDone}(); }}\n"), static v => v.Contains(NotDone, StringComparison.Ordinal));
    }

    [Fact]
    public void Regions_are_reported_but_not_inside_strings()
    {
        Assert.Contains(Scan("src/Ag1.Domain/R.cs", "namespace N;\npublic sealed class R\n{\n    #region x\n    #endregion\n}\n"), static v => v.Contains("#region", StringComparison.Ordinal));
        Assert.Empty(Scan("src/Ag1.Domain/S.cs", "namespace N;\npublic sealed class S { const string X = \"#region\"; }\n"));
    }

    [Fact]
    public void A_skipped_test_is_reported_in_tests_only()
    {
        const string Skipped = "namespace N;\npublic sealed class T { [Fact(Skip = \"later\")] public void M() { } }\n";

        Assert.Contains(Scan("tests/Ag1.Domain.Tests/T.cs", Skipped), static v => v.Contains("skips a test", StringComparison.Ordinal));
        Assert.Empty(Scan("src/Ag1.Domain/T.cs", Skipped));
        Assert.Empty(Scan("tests/Ag1.Domain.Tests/U.cs", "namespace N;\npublic sealed class U { const string X = \"Skip = 1\"; }\n"));
    }

    [Fact]
    public void A_partial_type_needs_a_source_generator()
    {
        Assert.Contains(Scan("src/Ag1.Domain/P.cs", "namespace N;\npublic sealed partial class P { }\n"), static v => v.Contains("partial type", StringComparison.Ordinal));
        Assert.Empty(Scan("src/Ag1.Domain/Q.cs", "namespace N;\ninternal sealed partial class Q : System.Text.Json.Serialization.JsonSerializerContext { }\n"));
        Assert.Empty(Scan("src/Ag1.Domain/L.cs", "namespace N;\ninternal static partial class L { [LoggerMessage(Message = \"m\")] static partial void M(); }\n"));
        Assert.Empty(Scan("tests/Ag1.Probe.Tests/W.cs", "namespace N;\ninternal static partial class W { [LibraryImport(\"kernel32.dll\")] private static partial int M(); }\n"));
        Assert.Empty(Scan("src/Ag1.Desktop.Presentation/V.cs", "namespace N;\npublic sealed partial class V { [ObservableProperty] public partial int X { get; set; } }\n"));
        Assert.Empty(Scan("src/Ag1.Desktop/W.xaml.cs", "namespace N;\ninternal sealed partial class W { W() { InitializeComponent(); } }\n"));
        Assert.Contains(Scan("src/Ag1.Desktop/X.cs", "namespace N;\ninternal sealed partial class X { X() { InitializeComponent(); } }\n"), static v => v.Contains("partial type", StringComparison.Ordinal));
        Assert.Contains(Scan("src/Ag1.Desktop/Y.xaml.cs", "namespace N;\ninternal sealed partial class Y { }\n"), static v => v.Contains("partial type", StringComparison.Ordinal));
        Assert.Contains(Scan("src/Ag1.Desktop/Z.xaml.cs", "namespace N;\ninternal sealed partial class Z { // InitializeComponent();\n}\n"), static v => v.Contains("partial type", StringComparison.Ordinal));
    }

    [Fact]
    public void Two_public_types_in_one_file_are_reported_outside_the_contracts_assembly()
    {
        const string Two = "namespace N;\npublic sealed class A { }\npublic sealed record B(int X);\n";
        const string Nested = "namespace N;\npublic sealed class Outer\n{\n    public sealed class Inner { }\n    public sealed record Leaf(int X);\n}\n";

        Assert.Contains(Scan("src/Ag1.Domain/Two.cs", Two), static v => v.Contains("2 public types", StringComparison.Ordinal));
        Assert.Empty(Scan("src/Ag1.Contracts/Events/Two.cs", Two));
        Assert.Empty(Scan("src/Ag1.Domain/Nested.cs", Nested));
        Assert.Empty(Scan("src/Ag1.Domain/Mixed.cs", "namespace N;\npublic sealed class A { }\ninternal sealed class B { }\n"));
    }

    [Fact]
    public void Literals_and_comments_do_not_confuse_brace_matching()
    {
        const string Tricky = """"
            namespace N;

            public sealed class Tricky
            {
                private const char Open = '{';
                private const string Verbatim = @"a "" quote and a } brace";
                private const string Raw = """
                    } } } class Fake { {
                    """;
                private static string Interpolated(int x) => $"{x} }} {{";
                /* a block comment with } and
                   class Other { */
                public int Value => 1;
            }
            """";

        Assert.Empty(Scan("src/Ag1.Domain/Tricky.cs", Tricky));
        Assert.Equal(1, CodeText.BraceDepthAt(CodeText.BlankCommentsAndLiterals(Tricky), Tricky.IndexOf("public int Value", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_repository_itself_is_clean()
    {
        IReadOnlyList<string> violations = SourceScan.Run(Ag1.Analyzers.Tests.RepositoryRoot.Path);

        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    private static List<string> Scan(string relativePath, string text)
    {
        var violations = new List<string>();
        SourceScan.ScanCodeFile(relativePath, text, violations);
        return violations;
    }
}
