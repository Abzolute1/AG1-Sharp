namespace Ag1.Gate.Steps;

/// <summary>
/// G6 for phase 4, AC-4.33 beyond the kernel (design spec §7.12.5 CV-8): the Host, the tool host and the
/// client word nothing for a model. Their compiled assemblies are read: none refers to a renderer of
/// context-bearing text, to anything that is marked as display for a person, or to a type of the kernel's
/// context, turn and execution code other than the settings a Host hands in. What a model is sent is made in
/// the kernel alone, where the architecture test of AC-4.33 follows every call. The scan is shown to see: the
/// kernel's own assembly, read the same way, does refer to the renderer.
/// </summary>
internal sealed class ReadPathScanStep : GateStep
{
    /// <summary>The assemblies that must word nothing, by project and file name.</summary>
    public static readonly IReadOnlyList<(string Project, string Assembly)> Scanned =
        [("Ag1.Host", "ag1s-host.dll"), ("Ag1.ToolHost", "ag1s-toolhost.dll"), ("Ag1.Cli", "ag1s.dll")];

    /// <summary>The members that turn a receipt into text a model reads.</summary>
    public static readonly IReadOnlyList<string> Renderers = ["Ag1.Contracts.Tools.IToolCatalog::Render", "Ag1.Contracts.Tools.IToolCatalog::SourceOf"];

    /// <summary>
    /// The kernel types a Host may name: its settings and what a session reports. Nothing here words a message a model reads.
    /// <c>WorkingSetting</c> is the working-memory choice a user sets, and <c>ContextViewState</c> folds a session's compile
    /// reports into the numbers and the one sentence the context panel shows a person (context pass 2B, 2026-12-03).
    /// </summary>
    public static readonly IReadOnlyList<string> Settings =
        ["Ag1.Kernel.Context.Compiler.CompilerOptions", "Ag1.Kernel.Context.Working.WorkingSetting", "Ag1.Kernel.Context.Working.ContextViewState"];

    private static readonly string[] Inner = ["Ag1.Kernel.Context", "Ag1.Kernel.Execution", "Ag1.Kernel.Turns"];
    private static readonly string[] Surface = ["TurnResult"];

    public override string Id => "G6";

    public override string Title => "read path of Host, tool host and client";

    public override Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string[] display = [.. new[] { ("Ag1.Contracts", "Ag1.Contracts.dll"), ("Ag1.Kernel", "Ag1.Kernel.dll"), ("Ag1.Tools", "Ag1.Tools.dll") }
            .SelectMany(built => Find(context, built.Item1, built.Item2))
            .SelectMany(static path => ReferenceScan.Marked(path, "DisplayOnlyAttribute"))
            .Distinct(StringComparer.Ordinal)];
        string[] kernel = [.. Find(context, "Ag1.Kernel", "Ag1.Kernel.dll")];
        if (kernel.Length == 0)
        {
            // Not a finding about the code: the step reads the Release build, and there is none to read (a Debug-only tree).
            return Task.FromResult(StepVerdict.Fail("there is no Release build to scan: src/Ag1.Kernel/bin/Release holds no Ag1.Kernel.dll; build the solution with -c Release first"));
        }

        if (display.Length == 0 || kernel.Length == 0 || !kernel.All(static path => ReferenceScan.Members(path).Contains(Renderers[0], StringComparer.Ordinal)))
        {
            return Task.FromResult(StepVerdict.Fail("the scan does not see what it looks for: the kernel's assembly shows no reference to the renderer, or nothing is marked as display"));
        }

        var problems = new List<string>();
        int scanned = 0;
        foreach ((string project, string assembly) in Scanned)
        {
            string[] built = [.. Find(context, project, assembly)];
            if (built.Length == 0)
            {
                problems.Add($"{assembly} is not built");
            }

            foreach (string path in built)
            {
                scanned++;
                problems.AddRange(Judge(ReferenceScan.Members(path), ReferenceScan.Types(path), display).Select(problem => $"{assembly} {problem}"));
            }
        }

        return Task.FromResult(problems.Count == 0
            ? StepVerdict.Pass($"{scanned} assemblies of the Host, the tool host and the client refer to no renderer, to none of the {display.Length} display-only members and to no inner type of the kernel; the kernel's assembly, read the same way, does refer to the renderer")
            : StepVerdict.Fail(string.Join("; ", problems.Distinct(StringComparer.Ordinal))));
    }

    /// <summary>What an assembly that must word nothing refers to and must not.</summary>
    public static IReadOnlyList<string> Judge(IReadOnlyList<string> members, IReadOnlyList<string> types, IReadOnlyList<string> display) =>
    [
        .. members.Where(member => Renderers.Contains(member, StringComparer.Ordinal)).Select(static member => $"refers to the renderer {member}"),
        .. members.Where(member => display.Contains(member, StringComparer.Ordinal)).Select(static member => $"refers to {member}, which is display for a person"),
        .. types.Where(IsInner).Select(static type => $"refers to the kernel's inner type {type}"),
    ];

    private static bool IsInner(string type) =>
        Array.Exists(Inner, space => type.StartsWith(space + ".", StringComparison.Ordinal))
        && !Settings.Contains(type, StringComparer.Ordinal)
        && !Surface.Contains(type[(type.LastIndexOf('.') + 1)..], StringComparer.Ordinal);

    private static IEnumerable<string> Find(GateContext context, string project, string assembly)
    {
        string output = Path.Combine(context.RepositoryRoot, "src", project, "bin", "Release");
        return Directory.Exists(output) ? Directory.EnumerateFiles(output, assembly, SearchOption.AllDirectories).Order(StringComparer.Ordinal) : [];
    }
}
