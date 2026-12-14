using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The changes a <c>submit_plan</c> call makes to a plan (2026-12-10), with the shapes of <c>todo</c>'s: <c>op add</c> adds a step, or
/// several through <c>items</c>; <c>op update</c> changes the members given of the step <c>id</c>; <c>op cancel</c> takes a step out;
/// <c>op decide</c> adds or changes a shared decision. A draft changes freely; an accepted plan changes only with a <c>reason</c>, and a
/// cancelled step stays in it, marked. A call that cannot be applied whole changes nothing, and its refusal names every member that is
/// wrong, by its path, and what it takes.
/// </summary>
internal sealed partial class PlanEdits
{
    /// <summary>The most steps a plan has: as many as the to-do list holds open.</summary>
    public const int MaxSteps = 50;

    /// <summary>The most shared decisions.</summary>
    public const int MaxDecisions = 20;

    /// <summary>The longest text of a step or decision: a to-do item's.</summary>
    public const int MaxText = 400;

    /// <summary>The longest check command.</summary>
    public const int MaxCheck = 1000;

    /// <summary>The longest reason, title or expected text.</summary>
    public const int MaxReason = 600;

    /// <summary>The most entries of a list member.</summary>
    public const int MaxList = 20;

    /// <summary>The longest entry of a list member: a path, a name, a step id or a place in a file.</summary>
    public const int MaxEntry = 300;

    private readonly List<PlanStep> _steps;
    private readonly List<PlanDecision> _decisions;
    private readonly List<string> _problems = [];
    private readonly List<string> _changed = [];
    private readonly bool _accepted;

    public PlanEdits(PlanDocument plan, bool accepted)
    {
        ArgumentNullException.ThrowIfNull(plan);
        (_steps, _decisions, _accepted, Title) = ([.. plan.Steps], [.. plan.Decisions], accepted, plan.Title);
    }

    /// <summary>The plan's title.</summary>
    public string? Title { get; }

    /// <summary>The ids of the steps and decisions the call changed, in order.</summary>
    public IReadOnlyList<string> Changed => _changed;

    /// <summary>The plan after the call of <paramref name="op"/> with <paramref name="arguments"/>.</summary>
    /// <exception cref="ToolException">Anything of the call is wrong: every problem, in one message; nothing changed.</exception>
    public PlanDocument Apply(string op, JsonElement arguments)
    {
        if (_accepted && Text(arguments, "reason") is not { Length: > 0 and <= MaxReason })
        {
            _problems.Add($"$/reason: the plan is accepted, so op {op} needs reason, 1 to {MaxReason} characters, saying why it changes; the owner sees it");
        }

        List<(string Path, JsonElement Item)> items = Items(arguments);
        foreach ((string path, JsonElement item) in items)
        {
            switch (op)
            {
                case "add":
                    Add(path, item);
                    break;
                case "update":
                    Update(path, item);
                    break;
                case "cancel":
                    Cancel(path, item, Text(arguments, "reason"));
                    break;
                case "decide":
                    Decide(path, item);
                    break;
            }
        }

        if (items.Count == 0)
        {
            _problems.Add(op is "add" or "decide" ? $"$/text: op {op} needs text, or items: [{{\"text\": ...}}, ...] for several" : $"$/id: op {op} needs the step's id, or items: [{{\"id\": ...}}, ...] for several");
        }

        if (_steps.Count > MaxSteps)
        {
            _problems.Add(string.Create(CultureInfo.InvariantCulture, $"$/items: a plan has at most {MaxSteps} steps; this would make {_steps.Count}: put small steps together"));
        }

        if (_problems.Count > 0)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "Nothing was changed. Fix these and send the call again: " + string.Join("; ", _problems) + ".");
        }

        return new PlanDocument(Title, _steps, _decisions);
    }

    /// <summary>The call's items: its <c>items</c>, each with its path, or the call itself when it has a member of one.</summary>
    private static List<(string Path, JsonElement Item)> Items(JsonElement arguments)
    {
        var items = new List<(string Path, JsonElement Item)>();
        if (arguments.TryGetProperty("id", out _) || arguments.TryGetProperty("text", out _))
        {
            items.Add(("$", arguments));
        }

        if (arguments.TryGetProperty("items", out JsonElement listed) && listed.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement item in listed.EnumerateArray())
            {
                items.Add((string.Create(CultureInfo.InvariantCulture, $"$/items/{index++}"), item));
            }
        }

        return items;
    }

    private void Add(string path, JsonElement item)
    {
        if (!Object(path, item))
        {
            return;
        }

        string? id = Text(item, "id");
        if (id is not null && Find(id) is not null)
        {
            _problems.Add($"{path}/id: the plan already has a step {id}; send op update to change it, or leave id out for a new one");
            return;
        }

        if (id is not null && !IsId(id))
        {
            _problems.Add($"{path}/id: '{Cut(id)}' is not a step id: 1 to 16 letters, digits, '.', '-' or '_', such as S4");
            return;
        }

        string? text = Text(item, "text");
        if (text is not { Length: > 0 and <= MaxText })
        {
            _problems.Add($"{path}/text: a step needs text, 1 to {MaxText} characters, saying what it is{Length(text)}");
            return;
        }

        var step = new PlanStep(id ?? NextId("S", _steps.Select(static step => step.Id)), text, [], [], null, null, null, [], [], null);
        if (Members(path, item, step) is { } built)
        {
            _steps.Add(built);
            _changed.Add(built.Id);
        }
    }

    private void Update(string path, JsonElement item)
    {
        if (!Object(path, item) || Existing(path, item) is not { } index)
        {
            return;
        }

        PlanStep step = _steps[index];
        if (step.Cancelled is not null)
        {
            _problems.Add($"{path}/id: step {step.Id} is cancelled; add a new step for the work that remains");
            return;
        }

        string? text = Text(item, "text");
        if (item.TryGetProperty("text", out _) && text is not { Length: > 0 and <= MaxText })
        {
            _problems.Add($"{path}/text: a step's text is 1 to {MaxText} characters{Length(text)}");
            return;
        }

        if (Members(path, item, step with { Text = text ?? step.Text }) is { } built)
        {
            _steps[index] = built;
            _changed.Add(built.Id);
        }
    }

    private void Cancel(string path, JsonElement item, string? reason)
    {
        if (!Object(path, item) || Existing(path, item) is not { } index)
        {
            return;
        }

        PlanStep step = _steps[index];
        _changed.Add(step.Id);
        if (!_accepted)
        {
            // A draft's step is simply taken out; a step that names it is then named by the plan's checks.
            _steps.RemoveAt(index);
        }
        else if (step.Cancelled is null)
        {
            _steps[index] = step with { Cancelled = reason ?? string.Empty };
        }
    }

    private void Decide(string path, JsonElement item)
    {
        if (!Object(path, item))
        {
            return;
        }

        string? text = Text(item, "text");
        if (text is not { Length: > 0 and <= MaxText })
        {
            _problems.Add($"{path}/text: a decision needs text, 1 to {MaxText} characters{Length(text)}");
            return;
        }

        if (Text(item, "id") is { } id)
        {
            int index = _decisions.FindIndex(decision => string.Equals(decision.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                _problems.Add($"{path}/id: the plan has no decision {Cut(id)}; leave id out to add one" + Ids(_decisions.Select(static decision => decision.Id)));
                return;
            }

            _decisions[index] = _decisions[index] with { Text = text };
            _changed.Add(id);
            return;
        }

        if (_decisions.Count >= MaxDecisions)
        {
            _problems.Add($"{path}: a plan has at most {MaxDecisions} decisions; change one with its id instead");
            return;
        }

        var added = new PlanDecision(NextId("D", _decisions.Select(static decision => decision.Id)), text);
        _decisions.Add(added);
        _changed.Add(added.Id);
    }

    /// <summary>The step <paramref name="item"/> names by id, as its index; null, with the problem said, when it names none.</summary>
    private int? Existing(string path, JsonElement item)
    {
        if (Text(item, "id") is not { } id)
        {
            _problems.Add($"{path}/id: name the step by its id" + Ids(_steps.Select(static step => step.Id)));
            return null;
        }

        int index = _steps.FindIndex(step => string.Equals(step.Id, id, StringComparison.Ordinal));
        if (index < 0)
        {
            _problems.Add($"{path}/id: the plan has no step {Cut(id)}" + Ids(_steps.Select(static step => step.Id)));
            return null;
        }

        return index;
    }

    /// <summary><paramref name="step"/> with each member <paramref name="item"/> gives; null, with every problem said, when one is wrong.</summary>
    private PlanStep? Members(string path, JsonElement item, PlanStep step)
    {
        int before = _problems.Count;
        PlanStep built = step with
        {
            Produces = List(path, item, "produces") ?? step.Produces,
            Exports = List(path, item, "exports") ?? step.Exports,
            After = List(path, item, "after") ?? step.After,
            Spec = List(path, item, "spec") ?? step.Spec,
            Check = Member(path, item, "check", MaxCheck) ?? step.Check,
            Expect = Member(path, item, "expect", MaxReason) ?? step.Expect,
            Verifier = Member(path, item, "verifier", MaxEntry) ?? step.Verifier,
            Group = Member(path, item, "group", 64) ?? step.Group,
        };
        foreach ((string place, int index) in built.Spec.Select(static (place, index) => (place, index)).Where(static entry => SpecPlace.Parse(entry.place) is null))
        {
            _problems.Add(string.Create(CultureInfo.InvariantCulture, $"{path}/spec/{index}: '{Cut(place)}' is not FILE:first-last or FILE:line, such as SPEC.md:165-224"));
        }

        return _problems.Count == before ? built : null;
    }

    private string? Member(string path, JsonElement item, string name, int most)
    {
        if (!item.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } text || text.Length > most)
        {
            _problems.Add($"{path}/{name}: {name} is text of 1 to {most} characters");
            return null;
        }

        return text;
    }

    private string[]? List(string path, JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > MaxList
            || value.EnumerateArray().Any(static entry => entry.ValueKind != JsonValueKind.String || entry.GetString() is not { Length: > 0 and <= MaxEntry }))
        {
            _problems.Add($"{path}/{name}: {name} is a list of at most {MaxList} texts, each 1 to {MaxEntry} characters");
            return null;
        }

        return [.. value.EnumerateArray().Select(static entry => entry.GetString()!.Trim())];
    }

    private bool Object(string path, JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        _problems.Add($"{path}: each item is an object with the members of one step");
        return false;
    }

    private PlanStep? Find(string id) => _steps.FirstOrDefault(step => string.Equals(step.Id, id, StringComparison.Ordinal));

    /// <summary>The first id <paramref name="prefix"/>N the plan does not have yet, N counting from 1.</summary>
    private static string NextId(string prefix, IEnumerable<string> taken)
    {
        var used = new HashSet<string>(taken, StringComparer.Ordinal);
        int number = 1;
        while (used.Contains(prefix + number.ToString(CultureInfo.InvariantCulture)))
        {
            number++;
        }

        return prefix + number.ToString(CultureInfo.InvariantCulture);
    }

    private static string Ids(IEnumerable<string> ids)
    {
        string[] known = [.. ids.Take(60)];
        return known.Length == 0 ? "; it has none yet" : "; it has " + string.Join(", ", known);
    }

    /// <summary>Whether <paramref name="id"/> is a step id: 1 to 16 letters, digits, '.', '-' or '_'.</summary>
    public static bool IsId(string id) => IdPattern().IsMatch(id);

    /// <summary>The length of a text that is too long, as the refusal names it; nothing for a text that is missing or empty.</summary>
    private static string Length(string? text) =>
        text is { Length: > MaxText } ? string.Create(CultureInfo.InvariantCulture, $"; this one is {text.Length:N0}: shorten it, and put detail in a decision or a file") : string.Empty;

    private static string Cut(string text) => text.Length <= 60 ? text : text[..60] + "…";

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex("^[A-Za-z0-9._-]{1,16}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IdPattern();
}
