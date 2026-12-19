using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Goals;

/// <summary>
/// What the user asks a goal to achieve (P4.4 contract 1, <c>GoalSpec</c>; plan revision 43, G2): the objective, the
/// acceptance criteria, the mode, whether tests may change, and the budgets. The limits are the journal's (schema 6,
/// part 2d), checked here first so that a spec outside them starts no turn. Since row D-P8-119 an objective and a criterion have no
/// length of their own: together they fit what really holds them, the first turn's prompt and the journal's record.
/// </summary>
/// <param name="Objective">At least one character that is not white space; with the criteria within <see cref="MaxText"/> and <see cref="MaxRecordBytes"/>.</param>
/// <param name="Criteria">At most 20, each with a character that is not white space.</param>
/// <param name="Mode"><see cref="GoalMode.Direct"/> or <see cref="GoalMode.PlanFirst"/>.</param>
/// <param name="AllowTestChanges">Whether the goal may change what its verifiers' protected globs match.</param>
/// <param name="Budgets">The budgets; null for the defaults (R2).</param>
/// <param name="Requirements">Non-negotiable requirements, each with a verifier that independently proves it.</param>
/// <param name="Rigorous">
/// Whether the goal is rigorous (2026-12-10): it pins each active verifier's strength check too, so that it completes only once its tests
/// were shown to notice small changes of the code.
/// </param>
/// <param name="Specs">The files that are its specification, relative to the workspace root (2026-12-10); at most <see cref="MaxSpecs"/>.</param>
/// <param name="PlanByRule">Whether a plan that passes the harness's checks is accepted by the owner's rule, without asking (2026-12-10); plan first only.</param>
/// <param name="NoPlanOffer">Whether the goal starts as given even when it is large and the owner's setting offers plan first (2026-12-11), as a script asks.</param>
public sealed record GoalSpec(
    string Objective,
    IReadOnlyList<string> Criteria,
    GoalMode Mode,
    bool AllowTestChanges = false,
    GoalBudgets? Budgets = null,
    IReadOnlyList<GoalRequirement>? Requirements = null,
    bool Rigorous = false,
    IReadOnlyList<string>? Specs = null,
    bool PlanByRule = false,
    bool NoPlanOffer = false)
{
    /// <summary>The most specification files.</summary>
    public const int MaxSpecs = 8;

    /// <summary>The specification files as a non-null list.</summary>
    public IReadOnlyList<string> SpecFiles => Specs ?? [];

    /// <summary>
    /// The skill the owner started with <c>/name</c> at the start of the objective (2026-12-11): the invoked-skill block the Host placed
    /// (<c>Ag1.Contracts.Tools.SkillBlocks</c>), given to the model once, after the statement in the goal's opening message, in the skill's
    /// frame. It is never part of the objective: what the goal keeps, shows in the state and in the lists, and gives its reviewer is the
    /// owner's own words. Null when the objective starts no skill.
    /// </summary>
    public string? Invoked { get; init; }

    /// <summary>The prompt of the turn that starts the goal: its <see cref="Statement"/>, then the skill the owner started, if any.</summary>
    public string Opening() => Invoked is null ? Statement() : Statement().TrimEnd() + "\n\n" + Invoked;

    /// <summary>The most criteria.</summary>
    public const int MaxCriteria = 20;

    /// <summary>The most non-negotiable requirements.</summary>
    public const int MaxRequirements = 20;

    /// <summary>The longest id of a non-negotiable requirement, as the journal records one (its verifier ids' limit).</summary>
    public const int MaxRequirementId = 128;

    /// <summary>The requirements as a non-null list, including when an older client did not send the optional member.</summary>
    public IReadOnlyList<GoalRequirement> RequiredProofs => Requirements ?? [];

    /// <summary>The longest reason a goal is cancelled with, in characters, as the journal takes it.</summary>
    public const int MaxReason = 600;

    /// <summary>
    /// The most characters of the objective and the criteria together (row D-P8-119): the goal's first turn has its statement as its
    /// prompt, a prompt is at most <see cref="Turns.TurnRunner.MaxPromptChars"/>, and the statement's own words take less than the
    /// thousand left.
    /// </summary>
    public const int MaxText = Turns.TurnRunner.MaxPromptChars - 1_000;

    /// <summary>
    /// The most bytes the objective and the criteria may take as the journal writes them (row D-P8-119): <c>goal.started</c> carries them
    /// in one record of at most <see cref="CanonicalJson.MaxInputBytes"/>, and 64 KiB are left for the rest of it, the pinned verifiers
    /// among them. A plain ASCII character takes one byte; any other at most six, escaped.
    /// </summary>
    public const int MaxRecordBytes = CanonicalJson.MaxInputBytes - (64 * 1024);

    /// <summary>
    /// The default budgets, Standard (R2): 2,000,000 tokens, 4 h, 500 tool calls, 300 model requests. A goal on a priced model starts with
    /// them when none are given; a local or unpriced model starts with the Overnight preset (<see cref="WithDefault"/>, row D-P8-115).
    /// </summary>
    public static readonly GoalBudgets DefaultBudgets = new(2_000_000, 14_400_000, 500, 300);

    /// <summary>The Overnight preset for a local or unpriced model. Unlimited operation remains an explicit choice.</summary>
    public static readonly GoalBudgets OvernightBudgets = new(20_000_000, 57_600_000, 5_000, 3_000);

    /// <summary>The budgets the goal runs with.</summary>
    public GoalBudgets EffectiveBudgets => Budgets ?? DefaultBudgets;

    /// <summary>
    /// Whether the session's model, as <paramref name="options"/> name it, costs something per token (the owner, 2026-12-05, row
    /// D-P8-115): a known price that is not free. False for a model on this PC and for one the catalog gives no price; null when the
    /// options name no model at all (a Kernel run without the Host's model facts), which keeps the Standard default.
    /// </summary>
    public static bool? Priced(KernelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Metered is not { } metered ? null : metered.Price is { Free: false } price && price.Check() is null;
    }

    /// <summary>
    /// The spec with the default rule applied when it names no budgets (row D-P8-115): Overnight on a local or unpriced model
    /// (<paramref name="priced"/> false), Standard on a priced one or one whose cost is not known. An explicit choice always wins.
    /// </summary>
    public GoalSpec WithDefault(bool? priced) => Budgets is not null ? this : this with { Budgets = priced == false ? OvernightBudgets : DefaultBudgets };

    /// <summary>Refuses a spec outside the limits, saying which.</summary>
    /// <exception cref="MalformedValueException">The spec is outside its limits.</exception>
    public void Validate()
    {
        string? problem = Objective.Trim().Length == 0 ? "the objective is empty"
            : Criteria.Count > MaxCriteria ? $"a goal has at most {MaxCriteria} acceptance criteria"
            : Criteria.Any(static criterion => criterion.Trim().Length == 0) ? "an acceptance criterion is empty"
            : RequiredProofs.Count > MaxRequirements ? $"a goal has at most {MaxRequirements} non-negotiable requirements"
            : RequiredProofs.Any(static requirement => requirement.Id.Trim().Length == 0 || requirement.Text.Trim().Length == 0 || requirement.VerifierId.Trim().Length == 0) ? "a non-negotiable requirement has an empty id, text or verifier"
            : RequiredProofs.FirstOrDefault(static requirement => !IsRequirementId(requirement.Id)) is { } badId
                ? $"a non-negotiable requirement's id is 1 to {MaxRequirementId} lower-case letters, digits, '.', '-' or '_', such as r1 or puzzles; '{badId.Id}' is not"
            : RequiredProofs.Select(static requirement => requirement.Id).Distinct(StringComparer.Ordinal).Count() != RequiredProofs.Count ? "non-negotiable requirement ids must be unique"
            : Mode is not (GoalMode.Direct or GoalMode.PlanFirst) ? "a goal's mode is direct or plan first"
            : SpecFiles.Count > MaxSpecs ? $"a goal has at most {MaxSpecs} specification files"
            : SpecFiles.Any(static path => path.Trim().Length is 0 or > 1024) ? "a specification file's path is 1 to 1024 characters"
            : SpecFiles.Distinct(StringComparer.Ordinal).Count() != SpecFiles.Count ? "a specification file is named twice"
            : PlanByRule && Mode != GoalMode.PlanFirst ? "a plan is accepted by rule only for a plan-first goal"
            : !Sane(EffectiveBudgets) ? "each limit of its budget is at least 1"
            : TooLong();
        if (problem is not null)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"The goal cannot start: {problem}.");
        }
    }

    /// <summary>
    /// Whether <paramref name="id"/> is a requirement id the journal records (review of 2026-12-10): 1 to <see cref="MaxRequirementId"/>
    /// lower-case ASCII letters, digits, <c>.</c>, <c>-</c> or <c>_</c>, as the journal's goal rules take it.
    /// </summary>
    private static bool IsRequirementId(string id) =>
        id.Length is > 0 and <= MaxRequirementId && id.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_');

    /// <summary>
    /// Why the objective, criteria and non-negotiable requirements do not fit one goal, or null when they do (row D-P8-119): together at most <see cref="MaxText"/>
    /// characters, the most the first turn's prompt holds, and at most <see cref="MaxRecordBytes"/> as the journal's record writes them.
    /// The words say the real reason and what to do instead.
    /// </summary>
    private string? TooLong()
    {
        long units = Objective.Length + Criteria.Sum(static criterion => (long)criterion.Length) + RequiredProofs.Sum(static requirement => (long)requirement.Id.Length + requirement.Text.Length + requirement.VerifierId.Length);
        bool fits = units <= MaxText && RecordBytes(Objective) + Criteria.Sum(RecordBytes) + RequiredProofs.Sum(static requirement => RecordBytes(requirement.Id) + RecordBytes(requirement.Text) + RecordBytes(requirement.VerifierId)) <= MaxRecordBytes;
        return fits ? null : string.Create(
            CultureInfo.InvariantCulture,
            $"the objective, criteria and non-negotiable requirements are {units:N0} characters, more than one goal can hold ({MaxText:N0}, and fewer when much of the text is not plain English letters, which take more room in the journal). Put the specification in a file in the folder and name it in the objective");
    }

    /// <summary>
    /// The most bytes <paramref name="text"/> takes as a JSON string of the journal's record: one for a plain ASCII character, six for any
    /// character the serializer escapes, which is every other one at most. A bound, never less than what is written.
    /// </summary>
    private static long RecordBytes(string text)
    {
        long bytes = 0;
        foreach (char one in text)
        {
            bytes += one is >= ' ' and <= '~' and not ('"' or '\\' or '&' or '\'' or '<' or '>' or '+' or '`') ? 1 : 6;
        }

        return bytes;
    }

    /// <summary>
    /// Whether every limit of <paramref name="budgets"/> is at least 1 (row D-P8-115): there is no highest limit, and a dimension at its
    /// type's largest value has none; the ledger only ever sums what was spent, which cannot overflow either.
    /// </summary>
    public static bool Sane(GoalBudgets budgets)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        return budgets is { Tokens: >= 1, WallClockMs: >= 1, ToolCalls: >= 1, ModelRequests: >= 1 };
    }

    /// <summary>
    /// The goal statement, the prompt of the turn that starts the goal (G2): the user's objective and criteria, the
    /// mode, and what the mode means for the turn.
    /// </summary>
    public string Statement()
    {
        var text = new StringBuilder("Goal: ").Append(Objective.Trim()).Append('\n');
        if (Criteria.Count > 0)
        {
            text.Append("Acceptance criteria:\n");
            for (int i = 0; i < Criteria.Count; i++)
            {
                text.Append(CultureInfo.InvariantCulture, $"{i + 1}. {Criteria[i].Trim()}\n");
            }
        }

        if (RequiredProofs.Count > 0)
        {
            text.Append("Non-negotiable requirements (cite each named verifier's latest result, which must pass after the last change):\n");
            foreach (GoalRequirement requirement in RequiredProofs)
            {
                text.Append("- [").Append(requirement.Id.Trim()).Append("] ").Append(requirement.Text.Trim()).Append(" (proof: ").Append(requirement.VerifierId.Trim()).Append(")\n");
            }
        }

        text.Append(Mode == GoalMode.PlanFirst
            ? PlanFirstText()
            : "Mode: direct.\n");
        if (AllowTestChanges)
        {
            text.Append("Tests may be changed for this goal.\n");
        }

        if (Rigorous)
        {
            text.Append("Rigorous: where a verifier can measure it, the goal completes only once a strength check shows that the tests notice small changes of the code; the goal's verifiers say which apply.\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// What a plan-first goal's statement says of the mode (2026-12-10): the plan is drafted step by step while reading, and the
    /// specification files are named, since the plan cites them.
    /// </summary>
    private string PlanFirstText()
    {
        string specs = SpecFiles.Count == 0 ? string.Empty
            : $" The specification is {string.Join(", ", SpecFiles.Select(static path => path.Trim()))}: read all of it, and cite its lines in the steps.";
        return "Mode: plan first. Read and investigate only; nothing can change the workspace until the user accepts the plan. Draft the plan "
            + "with submit_plan while you read (op add, a step or several at a time), then send op submit." + specs + "\n";
    }
}
