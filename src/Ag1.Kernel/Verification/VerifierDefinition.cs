using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Verification;

/// <summary>
/// One verifier's command of one kind as it runs (P4.4 contract 8; plan revision 40, C2): its profile, kind, program
/// and argument vector, working directory, time limit, output limit, protected globs, and the program as the Host
/// pinned it. Its digest is SHA-256 of the canonical JSON of all of these.
/// </summary>
/// <param name="Id">The verifier.</param>
/// <param name="Kind">One of <see cref="VerifierKinds.All"/>: <c>build</c>, <c>test</c> or <c>strength</c>.</param>
/// <param name="Program">The program's file name.</param>
/// <param name="Arguments">The argument vector after the program.</param>
/// <param name="WorkingDirectory">The working directory relative to the workspace root; null for the root.</param>
/// <param name="TimeoutMs">The verifier's time limit, 300,000 ms; a strength check's 900,000 ms.</param>
/// <param name="OutputLimitBytes">The command output limit enforced by the tool host.</param>
/// <param name="ProtectedGlobs">The profile's protected globs.</param>
/// <param name="Pinned">The program as the Host pinned it inside a granted toolchain.</param>
internal sealed record VerifierDefinition(
    string Id,
    string Kind,
    string Program,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory,
    int TimeoutMs,
    long OutputLimitBytes,
    IReadOnlyList<string> ProtectedGlobs,
    InterpreterIdentity Pinned)
{
    /// <summary>A verifier's time limit unless a check gives another, and the most a check may give.</summary>
    public const int DefaultTimeoutMs = 300_000, MaxTimeoutMs = 1_800_000;

    /// <summary>A strength check's own time limit unless a check gives another (2026-12-10): it runs the tests many times.</summary>
    public const int StrengthTimeoutMs = 900_000;

    /// <summary><c>shell</c>'s output limit, which a verifier keeps too.</summary>
    public const long OutputLimit = ToolOutputChunk.MaxCommandBytes;

    /// <summary>
    /// The id a goal pins this definition by and a receipt names it by: <c>&lt;profile&gt;.&lt;kind&gt;</c> (plan revision 43,
    /// R2b), since a profile has a build and a test definition and the journal matches receipts to pinned verifiers by id.
    /// </summary>
    public string PinnedId => Id + "." + Kind;

    /// <summary>Whether only a rigorous goal pins it (<see cref="VerifierKinds.RigorousOnly"/>).</summary>
    public bool RigorousOnly => VerifierKinds.IsRigorousOnly(Kind);

    /// <summary>Whether <c>.ag1s/verify.json</c> defines it: it runs only once the owner activated it for a goal (plan revision 45).</summary>
    public bool FromFile { get; init; }

    /// <summary>The profile it was resolved from, whose "no tests" rule its receipts use (R4); a built-in one or the file's.</summary>
    public VerifierProfile? Profile { get; init; }

    /// <summary>
    /// The results format its receipts are read by (plan revision 60, B2, B3): a built-in profile's, for a test
    /// definition; null for a build, for a <c>.ag1s/verify.json</c> definition, and for a profile that has none.
    /// </summary>
    public ResultsFormat? CertifiedFormat => !FromFile && string.Equals(Kind, "test", StringComparison.Ordinal) ? Profile?.Results : null;

    /// <summary>The definition digest of contract 8; with the results format its receipts are read by, when it has one (B3).</summary>
    public Sha256Digest Digest
    {
        get
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("profile", Id);
                writer.WriteString("kind", Kind);
                writer.WriteString("program", Program);
                writer.WriteStartArray("arguments");
                foreach (string argument in Arguments)
                {
                    writer.WriteStringValue(argument);
                }

                writer.WriteEndArray();
                if (WorkingDirectory is { } directory)
                {
                    writer.WriteString("workingDirectory", directory);
                }

                writer.WriteNumber("timeoutMs", TimeoutMs);
                writer.WriteNumber("outputLimitBytes", OutputLimitBytes);
                writer.WriteStartArray("protectedGlobs");
                foreach (string glob in ProtectedGlobs)
                {
                    writer.WriteStringValue(glob);
                }

                writer.WriteEndArray();
                writer.WriteString("resolvedPath", Pinned.Path);
                writer.WriteString("sha256", Convert.ToHexStringLower(Pinned.Sha256.ToArray()));
                CertifiedFormat?.Write(writer);
                writer.WriteEndObject();
            }

            return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.ToArray()));
        }
    }
}
