namespace Ag1.Tools.Arguments;

/// <summary>
/// What the tool host's <c>check</c> receives (plan revision 40, C3): the invocation the Kernel resolved from the
/// verifier the model named, bound by the command digest that comes with it.
/// </summary>
/// <param name="Verifier">The verifier's id.</param>
/// <param name="Kind"><c>build</c>, <c>test</c> or <c>strength</c>.</param>
/// <param name="Program">The program's file name, pinned as <c>program:</c> and that name.</param>
/// <param name="Arguments">The argument vector after the program.</param>
/// <param name="Cwd">The working directory relative to the root; null for the root.</param>
/// <param name="Focus">For a strength check, the files the goal's own writes changed, which its changes are drawn from; empty for all.</param>
/// <param name="Protect">For a strength check, the profile's protected globs, which no change touches.</param>
/// <param name="Skill">
/// For a strength check, the skill the session's model is given that shows how to make tests notice changes, which a failed check's result
/// names (skills of 2026-12-10); null when the session has none.
/// </param>
public sealed record CheckInvocationArguments(
    string Verifier,
    string Kind,
    string Program,
    IReadOnlyList<string> Arguments,
    string? Cwd = null,
    IReadOnlyList<string>? Focus = null,
    IReadOnlyList<string>? Protect = null,
    string? Skill = null);
