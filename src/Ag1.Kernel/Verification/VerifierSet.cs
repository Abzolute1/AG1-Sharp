using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Verification;

/// <summary>
/// The verifiers of a workspace (P4.4 contract 8; plan revision 40, C1 and C2): every profile whose marker detection
/// found is active, its commands resolved to the programs the Host pinned inside the granted toolchains; a profile whose
/// program is pinned nowhere is unavailable, with the program it lacks. The config digest is SHA-256 over the sorted
/// definition digests and the digest of <c>.ag1s/verify.json</c>.
/// </summary>
/// <param name="Definitions">Every runnable command of the active verifiers.</param>
/// <param name="Unavailable">Each marked verifier that cannot run, and the program it lacks.</param>
internal sealed record VerifierSet(IReadOnlyList<VerifierDefinition> Definitions, IReadOnlyList<(string Id, string Program)> Unavailable)
{
    /// <summary>The marked verifiers <c>.ag1s/verify.json</c> defines or replaces, which await approval (plan revision 42, R11).</summary>
    public IReadOnlyList<string> Awaiting { get; init; } = [];

    /// <summary>The programs the awaiting verifiers run, each once: what the Host pins before they are asked about (plan revision 45, R11).</summary>
    public IReadOnlyList<string> AwaitingPrograms { get; init; } = [];

    /// <summary>The digest of <c>.ag1s/verify.json</c>; null when there is none.</summary>
    public Sha256Digest? FileDigest { get; init; }

    /// <summary>Why <c>.ag1s/verify.json</c> is invalid; null when it is valid or absent (R12).</summary>
    public string? FileProblem { get; init; }

    /// <summary>
    /// The fingerprint of the ignore rules in force, as the tool host reported it (audit of 2026-12-02, G1); null when
    /// the detection carried none. It is part of the config digest, so a goal pins the rules its revisions are taken under.
    /// </summary>
    public string? IgnoreRules { get; init; }

    /// <summary>
    /// The definitions only a rigorous goal pins (2026-12-10): each active built-in profile's strength check. They are kept apart from
    /// <see cref="Definitions"/>, so that what an ordinary goal pins and the configuration digest of a check outside a goal are what they were.
    /// </summary>
    public IReadOnlyList<VerifierDefinition> RigorousOnly { get; init; } = [];

    /// <summary>The definitions a goal pins: <see cref="Definitions"/>, and for a rigorous goal <see cref="RigorousOnly"/> after them.</summary>
    public IEnumerable<VerifierDefinition> PinnedBy(bool rigorous) => rigorous ? [.. Definitions, .. RigorousOnly] : Definitions;

    /// <summary>The prefix the Host names a verifier's pinned program with (C2).</summary>
    public const string ProgramPrefix = "program:";

    /// <summary>The digest of the empty string: <c>.ag1s/verify.json</c>'s place when there is none.</summary>
    private static readonly Sha256Digest NoUserFile = Sha256Digest.Compute([]);

    /// <summary>
    /// The set for what detection found (the receipt data of <c>verify.detect</c>) and the session's environment. A
    /// command of a <c>.ag1s/verify.json</c> verifier is active only when <paramref name="activated"/> holds its pinned
    /// id (plan revision 45, R13, R14) and its program is pinned; otherwise it awaits approval.
    /// </summary>
    public static VerifierSet Resolve(JsonElement detected, ToolHostEnvironment environment, Func<string, bool>? activated = null)
    {
        VerifierFile? file = VerifierFile.Read(detected, out string? problem);
        string? ignore = detected.ValueKind == JsonValueKind.Object && detected.TryGetProperty("ignoreRules", out JsonElement rules) && rules.ValueKind == JsonValueKind.String ? rules.GetString() : null;
        if (problem is not null)
        {
            // An invalid configuration never falls back to the built-in one (R12).
            return new VerifierSet([], []) { FileProblem = problem, IgnoreRules = ignore };
        }

        IReadOnlyList<VerifierProfile> defined = file?.Profiles ?? [];
        string[] markers = Strings(detected, "markers");
        string[] scripts = Strings(detected, "scripts");
        string? cmake = Strings(detected, "cmakeDirectories").OrderBy(static name => Encoding.UTF8.GetBytes(name), Utf8.Order).FirstOrDefault();
        var definitions = new List<VerifierDefinition>();
        var rigorous = new List<VerifierDefinition>();
        var unavailable = new List<(string, string)>();
        var awaiting = new List<string>();
        var awaitingPrograms = new List<string>();
        IEnumerable<VerifierProfile> profiles = [.. VerifierCatalog.Profiles.Where(builtIn => !defined.Any(replacing => string.Equals(replacing.Id, builtIn.Id, StringComparison.Ordinal))), .. defined];
        foreach (VerifierProfile profile in profiles.Where(profile => (profile.MarkedAlways || Marked(profile, markers)) && (!profile.NeedsCmakeDirectory || cmake is not null)))
        {
            var commands = new List<(string Kind, VerifierCommand Command, IReadOnlyList<string> Arguments)>();
            if (profile.Build is { } build && Arguments(build, scripts, cmake) is { } buildArguments)
            {
                commands.Add(("build", build, buildArguments));
            }

            commands.Add(("test", profile.Test, Arguments(profile.Test, scripts, cmake)!));
            if (profile.FromFile)
            {
                // Active only with the owner's approval for the goal that pins it (plan revision 42, R11; revision 45).
                awaitingPrograms.AddRange(commands.Select(static command => command.Command.Program).Where(program => !awaitingPrograms.Contains(program, StringComparer.Ordinal)));
                var approved = commands.Where(command => activated?.Invoke(profile.Id + "." + command.Kind) == true && environment.FindInterpreter(ProgramPrefix + command.Command.Program) is not null).ToList();
                if (approved.Count < commands.Count)
                {
                    awaiting.Add(profile.Id);
                }

                definitions.AddRange(approved.Select(command => Definition(profile, command.Kind, command.Command, command.Arguments, environment) with { FromFile = true }));
                continue;
            }

            if (commands.FirstOrDefault(command => environment.FindInterpreter(ProgramPrefix + command.Command.Program) is null) is { Command: not null } missing)
            {
                unavailable.Add((profile.Id, missing.Command.Program));
                continue;
            }

            definitions.AddRange(commands.Select(command => Definition(profile, command.Kind, command.Command, command.Arguments, environment)));
            if (profile.HasStrength)
            {
                // The strength check runs the profile's own test command, whose program was just found pinned (2026-12-10).
                rigorous.Add(Definition(profile, VerifierKinds.Strength, profile.Test, Arguments(profile.Test, scripts, cmake)!, environment));
            }
        }

        return new VerifierSet(definitions, unavailable)
        {
            Awaiting = awaiting,
            AwaitingPrograms = awaitingPrograms,
            FileDigest = file?.Digest,
            IgnoreRules = ignore,
            RigorousOnly = rigorous,
        };
    }

    /// <summary>
    /// The <c>VerifierConfigDigest</c> of <paramref name="definitions"/>, <paramref name="userFile"/> and the ignore
    /// rules' fingerprint <paramref name="ignoreRules"/>, as <see cref="ConfigDigest(Sha256Digest?)"/>.
    /// </summary>
    public static Sha256Digest ConfigDigestOf(IEnumerable<VerifierDefinition> definitions, Sha256Digest? userFile, string? ignoreRules = null) =>
        new VerifierSet([.. definitions], []) { IgnoreRules = ignoreRules }.ConfigDigest(userFile);

    /// <summary>
    /// The <c>VerifierConfigDigest</c> a goal that pinned <paramref name="pinned"/> has under this detection (audit G1):
    /// the definitions of the pinned verifiers that are active now, the user file and the ignore rules, exactly as the
    /// goal's start computed it. Equal to the goal's own digest only while nothing it pinned has changed.
    /// </summary>
    public Sha256Digest PinnedConfigDigest(IEnumerable<string> pinned)
    {
        var ids = new HashSet<string>(pinned, StringComparer.Ordinal);
        return ConfigDigestOf(PinnedBy(rigorous: true).Where(definition => ids.Contains(definition.PinnedId)), FileDigest, IgnoreRules);
    }

    private static VerifierDefinition Definition(VerifierProfile profile, string kind, VerifierCommand command, IReadOnlyList<string> arguments, ToolHostEnvironment environment) => new(
        profile.Id,
        kind,
        command.Program,
        arguments,
        WorkingDirectory: null,
        VerifierKinds.IsRigorousOnly(kind) ? VerifierDefinition.StrengthTimeoutMs : VerifierDefinition.DefaultTimeoutMs,
        VerifierDefinition.OutputLimit,
        profile.ProtectedGlobs,
        environment.FindInterpreter(ProgramPrefix + command.Program)!)
    {
        Profile = profile,
    };

    /// <summary>The <c>VerifierConfigDigest</c> of this set, with the digest of its <c>.ag1s/verify.json</c> (R11).</summary>
    public Sha256Digest ConfigDigest() => ConfigDigest(FileDigest);

    /// <summary>
    /// The <c>VerifierConfigDigest</c>: the sorted definition digests, one per line, then the user file's digest, then,
    /// when the detection reported it, <c>ignore &lt;fingerprint&gt;</c> (audit G1).
    /// </summary>
    public Sha256Digest ConfigDigest(Sha256Digest? userFile)
    {
        string lines = string.Concat(Definitions.Select(static definition => definition.Digest.ToString()).Order(StringComparer.Ordinal).Select(static digest => digest + "\n"));
        string ignore = IgnoreRules is { } fingerprint ? "ignore " + fingerprint + "\n" : string.Empty;
        return Sha256Digest.Compute(Encoding.UTF8.GetBytes(lines + (userFile ?? NoUserFile) + "\n" + ignore));
    }

    /// <summary>
    /// The definition a check names; or null, and why there is none: <c>VerifierUnavailable</c> for a verifier whose
    /// program is in no granted toolchain, <c>ToolArgumentsInvalid</c> for a verifier or kind the workspace has not,
    /// or a kind several verifiers have (C2, C3).
    /// </summary>
    public VerifierDefinition? Find(string? verifier, string kind, out ToolException? refusal)
    {
        if (FileProblem is { } invalid)
        {
            refusal = new ToolException(ErrorCodes.VerifierFileInvalid, invalid + ". No check runs until it is fixed or removed.");
            return null;
        }

        if (verifier is not null && Awaiting.Contains(verifier, StringComparer.Ordinal))
        {
            refusal = new ToolException(
                ErrorCodes.VerifierUnavailable,
                $"The verifier {verifier} is defined by .ag1s/verify.json and awaits the owner's approval of its definition; it becomes active when a goal pins it with that approval.");
            return null;
        }

        VerifierDefinition[] candidates = [.. PinnedBy(rigorous: true).Where(definition => string.Equals(definition.Kind, kind, StringComparison.Ordinal) && (verifier is null || string.Equals(definition.Id, verifier, StringComparison.Ordinal)))];
        refusal = candidates.Length switch
        {
            1 => null,
            0 when verifier is not null && Unavailable.FirstOrDefault(one => string.Equals(one.Id, verifier, StringComparison.Ordinal)) is { Id: not null } lacking =>
                new ToolException(ErrorCodes.VerifierUnavailable, $"The verifier {verifier} is unavailable: {lacking.Program} is in no toolchain granted to this workspace. The owner can grant its toolchain."),
            0 when verifier is not null => Invalid($"The workspace has no active verifier {verifier} with a {kind} command; the active ones are: {Names()}."),
            0 => Invalid($"The workspace has no active verifier with a {kind} command; the active ones are: {Names()}{Lacking()}."),
            _ => Invalid($"Several active verifiers have a {kind} command; name one of: {string.Join(", ", candidates.Select(static candidate => candidate.Id))}."),
        };
        return refusal is null ? candidates[0] : null;
    }

    private static ToolException Invalid(string message) => new(ErrorCodes.ToolArgumentsInvalid, message);

    /// <summary>The unavailable verifiers, when there are any, so a check without a verifier learns why one is missing.</summary>
    private string Lacking() =>
        (Unavailable.Count == 0 ? string.Empty : "; unavailable, their program in no granted toolchain: " + string.Join(", ", Unavailable.Select(static one => $"{one.Id} ({one.Program})")))
        + (Awaiting.Count == 0 ? string.Empty : "; awaiting the owner's approval, from .ag1s/verify.json: " + string.Join(", ", Awaiting));

    private string Names() => Definitions.Count == 0 ? "none" : string.Join(", ", Definitions.Select(static definition => definition.Id).Distinct(StringComparer.Ordinal));

    private static bool Marked(VerifierProfile profile, string[] markers) =>
        markers.Any(marker => profile.MarkerNames.Contains(marker, StringComparer.OrdinalIgnoreCase) || profile.MarkerExtensions.Any(extension => marker.EndsWith(extension, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The command's arguments with <c>{script}</c> and <c>{dir}</c> filled; null when Node has no script to build (R1).</summary>
    private static IReadOnlyList<string>? Arguments(VerifierCommand command, string[] scripts, string? cmake)
    {
        string? script = command.ScriptFrom.FirstOrDefault(name => scripts.Contains(name, StringComparer.Ordinal));
        if (command.ScriptFrom.Count > 0 && script is null)
        {
            return null;
        }

        return [.. command.Arguments.Select(argument => argument.Replace("{script}", script ?? string.Empty, StringComparison.Ordinal).Replace("{dir}", cmake ?? string.Empty, StringComparison.Ordinal))];
    }

    private static string[] Strings(JsonElement holder, string name) =>
        holder.ValueKind == JsonValueKind.Object && holder.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Select(static item => item.GetString()!)]
            : [];

    private sealed class Utf8 : IComparer<byte[]>
    {
        public static readonly Utf8 Order = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
