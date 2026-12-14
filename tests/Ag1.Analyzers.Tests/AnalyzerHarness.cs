using System.Collections.Immutable;
using System.Globalization;
using Ag1.Domain.Authority;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ag1.Analyzers.Tests;

/// <summary>
/// Compiles a snippet in-process against the test host's own platform assemblies and Ag1.Domain, runs one
/// analyzer, and compares its diagnostics with the <c>// expect:AG100x</c> markers in the snippet. Nothing is
/// downloaded (design spec §3.2).
/// </summary>
internal static class AnalyzerHarness
{
    private const string Marker = "// expect:";

    /// <summary>Declarations every snippet may use: a single-use token, consuming and non-consuming sinks, a secret.</summary>
    public const string Prelude = """
        using System;
        using System.Collections.Generic;
        using Ag1.Domain.Authority;

        [SingleUse]
        public sealed class Token
        {
            private Token() { }
            public static Token Issue() => new();
            [Consumes] public void Use() { }
            public int Peek() => 0;
        }

        public static class Sink
        {
            public static void Take([Consumes] Token token) { }
            public static void Look(Token token) { }
            public static void Two(Token first, Token second) { }
        }

        [Secret]
        public sealed class ApiKey
        {
            public override string ToString() => "[secret]";
        }

        """;

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(LoadReferences);

    /// <summary>Asserts that <paramref name="analyzer"/> reports exactly the marked lines of <paramref name="body"/>.</summary>
    public static async Task VerifyAsync(DiagnosticAnalyzer analyzer, string body)
    {
        string source = Prelude + body;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        SyntaxTree tree = CSharpSyntaxTree.ParseText(
            source,
            new CSharpParseOptions(LanguageVersion.Latest),
            cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create(
            "Snippet",
            [tree],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        Diagnostic[] compileErrors = [.. compilation.GetDiagnostics(cancellationToken).Where(static d => d.Severity == DiagnosticSeverity.Error)];
        Assert.True(compileErrors.Length == 0, "The snippet does not compile:\n" + string.Join("\n", compileErrors.Select(static d => d.ToString())));

        ImmutableArray<Diagnostic> diagnostics = await compilation
            .WithAnalyzers([analyzer])
            .GetAnalyzerDiagnosticsAsync(cancellationToken);

        string[] actual = [.. diagnostics
            .Select(static d => Describe(d.Id, d.Location.GetLineSpan().StartLinePosition.Line))
            .Order(StringComparer.Ordinal)];
        string[] expected = [.. ExpectedFromMarkers(source).Order(StringComparer.Ordinal)];

        Assert.True(
            expected.SequenceEqual(actual, StringComparer.Ordinal),
            $"expected [{string.Join(", ", expected)}] but got [{string.Join(", ", actual)}]\n"
            + string.Join("\n", diagnostics.Select(static d => d.ToString())));
    }

    private static IEnumerable<string> ExpectedFromMarkers(string source)
    {
        string[] lines = source.Split('\n');
        for (int line = 0; line < lines.Length; line++)
        {
            int marker = lines[line].IndexOf(Marker, StringComparison.Ordinal);
            if (marker < 0)
            {
                continue;
            }

            foreach (string id in lines[line][(marker + Marker.Length)..].Trim().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                yield return Describe(id, line);
            }
        }
    }

    private static string Describe(string id, int zeroBasedLine) =>
        string.Create(CultureInfo.InvariantCulture, $"{id}@{zeroBasedLine + 1}");

    private static ImmutableArray<MetadataReference> LoadReferences()
    {
        string frameworkDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        IEnumerable<string> framework = trusted
            .Split(Path.PathSeparator)
            .Where(path => string.Equals(Path.GetDirectoryName(path), frameworkDirectory, StringComparison.OrdinalIgnoreCase));

        return [.. framework.Append(typeof(SingleUseAttribute).Assembly.Location).Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))];
    }
}
