using System.Globalization;
using System.Text.RegularExpressions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The harness's checks of a plan before the owner sees it (2026-12-10). It finds every problem at once, so that one refusal names them
/// all: a step that produces nothing or has no check; a check that cannot fail; a step with more products than one step should make;
/// an <c>after</c> that names no step, or steps that wait on each other; a file the goal names that no step produces; a specification
/// not read whole in the goal; a cited line past a specification's end; an export the cited lines do not contain; more steps than the
/// to-do list has room for. A pure function of what it is given; the facts come from the goal's journal and one contained digest run.
/// </summary>
internal static partial class PlanValidator
{
    /// <summary>The most files one step produces.</summary>
    public const int MostProducts = 6;

    /// <summary>The problems of <paramref name="plan"/>, in the order of the steps; none when it may be put to the owner.</summary>
    public static IReadOnlyList<string> Problems(PlanDocument plan, PlanFacts facts)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(facts);
        var problems = new List<string>();
        foreach (SpecReading spec in facts.Specs.Where(static spec => spec.Missing.Count > 0))
        {
            problems.Add($"{spec.Path} lines {string.Join(", ", spec.Missing.Select(Range))} have not been read in this goal; read them first");
        }

        PlanStep[] steps = [.. plan.Standing];
        if (steps.Length == 0)
        {
            problems.Add("the plan has no steps; add them with op add");
        }

        var ids = new HashSet<string>(plan.Steps.Select(static step => step.Id), StringComparer.Ordinal);
        foreach (PlanStep step in steps)
        {
            Step(step, ids, facts, problems);
        }

        problems.AddRange(Cycles(steps));
        // A path the goal names is produced by a step that produces it, also under a folder (2026-12-11): the goal's guide/a.html is the
        // step's dist/guide/a.html. One the goal only runs or reads may be another's to make: a decision of the plan that says so, which
        // the owner reads with the plan, answers for it. A file the goal asks to be made is answered for only by a step that makes it.
        string[] produced = [.. steps.SelectMany(static step => step.Produces).Select(Normal)];
        foreach (string path in facts.Named.Where(path => !Produced(produced, Normal(path))))
        {
            if (!facts.UseOnly.Contains(path, StringComparer.Ordinal))
            {
                problems.Add($"{path} is named by the goal and produced by no step");
            }
            else if (!Excused(plan, path))
            {
                problems.Add($"{path} is named by the goal and produced by no step. The goal only runs or reads it: if it is not this work's to make, say so with op decide, text \"{path} {NotOurs}: <why>\", which the owner reads with the plan; else add it to the produces of the step that makes it");
            }
        }

        if (steps.Length > facts.TodoRoom)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"the plan has {steps.Length} steps and the to-do list has room for {facts.TodoRoom} more open items; put small steps together"));
        }

        return problems;
    }

    /// <summary>What a decision says of a file the goal names that the plan does not make (2026-12-11), followed by a colon and why.</summary>
    public const string NotOurs = "is not this work's to make";

    /// <summary>The words before a path that say the goal makes it: then it is the work's to make, whatever else the goal says of it.</summary>
    private static readonly HashSet<string> MakeWords = new(
        ["create", "creates", "write", "writes", "make", "makes", "produce", "produces", "build", "builds", "add", "adds", "generate", "generates",
         "deliver", "delivers", "implement", "implements", "emit", "emits", "output", "outputs", "save", "saves", "edit", "edits", "update",
         "updates", "change", "changes", "fix", "fixes", "modify", "modifies"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>What ends a sentence or a clause, so that a verb of one is not taken for the next one's.</summary>
    private static readonly string[] ClauseEnds = [". ", ".\n", "\n", "? ", "! ", "; ", ": "];

    /// <summary>The words before a path that say the goal only uses it.</summary>
    private static readonly HashSet<string> UseWords = new(
        ["run", "runs", "execute", "executes", "read", "reads", "open", "opens", "pass", "passes", "call", "calls", "use", "uses", "inspect",
         "inspects", "look", "looks", "view", "views", "visit", "visits", "check", "checks", "consult", "consults", "invoke", "invokes", "see"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="text"/>, the goal's objective and criteria, only uses <paramref name="path"/> (2026-12-11): at every mention,
    /// the nearest verb before it in its clause is one that runs, reads or opens it ("The supervisor will run build/check.ps1"). A mention
    /// with a verb that makes it, or with no verb at all, makes it a file the work must produce. A use verb followed by "by" is passive and
    /// says nothing ("a suite run by npm test").
    /// </summary>
    public static bool UseOnly(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        bool any = false;
        for (int at = text.IndexOf(path, StringComparison.Ordinal); at >= 0; at = text.IndexOf(path, at + path.Length, StringComparison.Ordinal))
        {
            any = true;
            // The clause the mention is in: from the last end of a sentence or clause before it.
            int start = 0;
            foreach (string end in ClauseEnds)
            {
                int found = at == 0 ? -1 : text.LastIndexOf(end, at - 1, StringComparison.Ordinal);
                start = found >= 0 ? Math.Max(start, Math.Min(at, found + end.Length)) : start;
            }

            string[] words = [.. WordPattern().Matches(text[start..at]).Select(static word => word.Value)];
            string? verb = null;
            for (int i = words.Length - 1; i >= Math.Max(0, words.Length - 12) && verb is null; i--)
            {
                bool passive = i + 1 < words.Length && string.Equals(words[i + 1], "by", StringComparison.OrdinalIgnoreCase);
                verb = MakeWords.Contains(words[i]) ? "make" : UseWords.Contains(words[i]) && !passive ? "use" : null;
            }

            if (verb is not "use")
            {
                return false;
            }
        }

        return any;
    }

    /// <summary>The paths the goal's text names that do not exist yet: tokens with a folder and an extension, such as <c>site/index.html</c>.</summary>
    public static IReadOnlyList<string> NamedPaths(string text) =>
        [.. PathPattern().Matches(text ?? string.Empty).Select(static match => match.Value.TrimEnd('.', ',', ';', ':', ')')).Where(static path => path.Contains('/', StringComparison.Ordinal) && !path.Contains("//", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)];

    private static void Step(PlanStep step, HashSet<string> ids, PlanFacts facts, List<string> problems)
    {
        if (step.Produces.Count == 0)
        {
            problems.Add($"{step.Id} produces nothing (give produces: the files it makes or changes)");
        }
        else if (step.Produces.Count > MostProducts)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"{step.Id} produces {step.Produces.Count} files; a step produces at most {MostProducts}: split it"));
        }

        foreach (string path in step.Produces.Where(static path => Rooted(path) || path.Replace('\\', '/').Split('/').Contains("..")))
        {
            problems.Add($"{step.Id} produces '{path}', which is not a path inside the workspace");
        }

        if (step.Check is null && step.Verifier is null)
        {
            problems.Add($"{step.Id} has no check (give check: a shell command that exits 0 when the step is done, with expect: text its output must contain, or verifier)");
        }
        else if (step.Check is { } check && Trivial(check))
        {
            problems.Add($"{step.Id}'s check `{check}` passes whatever the work is; run the step's tests or the code it produces");
        }

        if (step.Verifier is { } whole && facts.Whole.Contains(whole, StringComparer.Ordinal))
        {
            problems.Add($"{step.Id}'s verifier {whole} judges the whole goal once every step is done, so no step names it; give the step a check of its own" + (facts.Verifiers.Count == 0 ? string.Empty : " or one of: " + string.Join(", ", facts.Verifiers)));
        }
        else if (step.Verifier is { } verifier && !facts.Verifiers.Contains(verifier, StringComparer.Ordinal))
        {
            problems.Add($"{step.Id}'s verifier {verifier} is not pinned for this goal" + (facts.Verifiers.Count == 0 ? "; it has none, so use check" : "; pinned: " + string.Join(", ", facts.Verifiers)));
        }

        foreach (string after in step.After.Where(after => !ids.Contains(after)))
        {
            problems.Add($"{step.Id} is after {after}, which is no step");
        }

        if (step.After.Contains(step.Id, StringComparer.Ordinal))
        {
            problems.Add($"{step.Id} is after itself");
        }

        Places(step, facts, problems);
    }

    /// <summary>Each cited place within its specification, and each export in the cited lines of one.</summary>
    private static void Places(PlanStep step, PlanFacts facts, List<string> problems)
    {
        SpecPlace[] places = [.. step.Spec.Select(SpecPlace.Parse).OfType<SpecPlace>()];
        foreach (SpecPlace place in places)
        {
            if (Spec(facts, place.Path) is { } spec && place.Last > spec.Lines)
            {
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{step.Id} cites {place}, but {spec.Path} has {spec.Lines} lines"));
            }
        }

        if (step.Exports.Count == 0 || facts.Specs.Count == 0)
        {
            return;
        }

        SpecPlace[] cited = [.. places.Where(place => Spec(facts, place.Path) is not null)];
        if (cited.Length == 0)
        {
            problems.Add($"{step.Id} names exports but cites no lines of {string.Join(" or ", facts.Specs.Select(static spec => spec.Path))} that give them (give spec: FILE:first-last)");
            return;
        }

        foreach (string export in step.Exports)
        {
            string name = Identifier(export);
            bool found = cited.Any(place => Spec(facts, place.Path) is { } spec
                && Enumerable.Range(place.First, place.Last - place.First + 1).Any(line => spec.Text.TryGetValue(line, out string? content) && Contains(content, name)));
            if (!found)
            {
                problems.Add($"{step.Id} exports '{export}', which {string.Join(", ", cited.Select(static place => place.ToString()))} does not contain");
            }
        }
    }

    /// <summary>Every cycle of <c>after</c>, each named once by its steps.</summary>
    private static List<string> Cycles(PlanStep[] steps)
    {
        var after = steps.ToDictionary(static step => step.Id, static step => step.After, StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<string>();
        foreach (PlanStep step in steps)
        {
            var path = new List<string>();
            Visit(step.Id, after, done, path, found);
        }

        return found;
    }

    private static void Visit(string id, Dictionary<string, IReadOnlyList<string>> after, HashSet<string> done, List<string> path, List<string> found)
    {
        int at = path.IndexOf(id);
        if (at >= 0)
        {
            string[] cycle = [.. path.Skip(at)];
            if (cycle.Length > 1)
            {
                found.Add(cycle.Length == 2 ? $"{cycle[0]} and {cycle[1]} are each after the other" : $"{string.Join(", ", cycle)} are after each other in a circle");
            }

            return;
        }

        if (done.Contains(id) || !after.TryGetValue(id, out IReadOnlyList<string>? next))
        {
            return;
        }

        path.Add(id);
        foreach (string before in next.Where(before => !string.Equals(before, id, StringComparison.Ordinal)))
        {
            Visit(before, after, done, path, found);
        }

        path.RemoveAt(path.Count - 1);
        done.Add(id);
    }

    /// <summary>Whether a check command passes whatever the work is: it only prints, or it hides its own failure.</summary>
    public static bool Trivial(string check) => TrivialPattern().IsMatch(check.Trim());

    private static SpecReading? Spec(PlanFacts facts, string path) =>
        facts.Specs.FirstOrDefault(spec => string.Equals(Normal(spec.Path), Normal(path), StringComparison.OrdinalIgnoreCase));

    private static string Identifier(string export)
    {
        Match match = IdentifierPattern().Match(export.Trim());
        return match.Success ? match.Value : export.Trim();
    }

    private static bool Contains(string line, string name)
    {
        int at = line.IndexOf(name, StringComparison.Ordinal);
        while (at >= 0)
        {
            bool before = at == 0 || !IsWord(line[at - 1]);
            bool afterEnd = at + name.Length == line.Length || !IsWord(line[at + name.Length]);
            if (before && afterEnd)
            {
                return true;
            }

            at = line.IndexOf(name, at + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    /// <summary>Whether a step produces <paramref name="named"/>, as it is or under a folder.</summary>
    private static bool Produced(string[] produced, string named) =>
        produced.Any(path => string.Equals(path, named, StringComparison.OrdinalIgnoreCase) || path.EndsWith("/" + named, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a decision of the plan says that <paramref name="path"/> is not this work's to make, and why.</summary>
    private static bool Excused(PlanDocument plan, string path) => plan.Decisions.Any(decision =>
    {
        string text = decision.Text.Replace('’', '\'');
        int said = text.IndexOf(NotOurs, StringComparison.OrdinalIgnoreCase);
        return said >= 0 && text.Contains(path, StringComparison.Ordinal) && text[(said + NotOurs.Length)..].Trim(' ', ':', '.', '-').Length >= 3;
    });

    private static bool Rooted(string path) => path.StartsWith('/') || path.StartsWith('\\') || (path.Length > 1 && path[1] == ':');

    private static string Normal(string path)
    {
        string normal = path.Trim().Replace('\\', '/');
        while (normal.StartsWith("./", StringComparison.Ordinal))
        {
            normal = normal[2..];
        }

        return normal;
    }

    private static string Range((int First, int Last) range) => range.First == range.Last
        ? range.First.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{range.First}-{range.Last}");

    [GeneratedRegex(@"(?<![\w./*<>$-])[A-Za-z0-9_][A-Za-z0-9_./-]*\.[A-Za-z][A-Za-z0-9]{0,7}(?![\w/*<>-])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PathPattern();

    [GeneratedRegex(@"^(?:(?:echo|true|exit\s+0|Write-Host|Write-Output|cd|ls|dir|pwd|rem|:)(?:\s.*)?|.*(?:\|\|\s*(?:true|exit\s+0|echo\b.*)|;\s*(?:exit\s+0|true))\s*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TrivialPattern();

    [GeneratedRegex(@"^[A-Za-z_$][\w$]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IdentifierPattern();

    [GeneratedRegex(@"[A-Za-z]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WordPattern();
}
