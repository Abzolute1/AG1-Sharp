using System.Globalization;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// What the approval card says for one request (the owner's decisions of 2026-12-13: "default is ALWAYS small, even between sessions").
/// Small, it is one row: <see cref="SmallLine"/>, made by AG1 from facts, the amber sign when the session read outside content, and the
/// buttons. Opened, it is the whole card: one title that carries the question, the thing asked about whole, one line of why, the
/// outside-rights line and the warning, the other fields as quiet facts, and everything that was under Details, in one opening. Every
/// card opens small when the owner's "Approval cards" is Small, and nothing remembers it was opened: a card is made fresh for each
/// question. With "Approval cards: Full" the card opens whole by itself, since the Kernel then accepts only an approval that showed every
/// field in full. Approve reports only the fields that were shown in full (<see cref="ApprovalViewModel.Shown"/>).
/// </summary>
public sealed class ApprovalCard : ObservableObject
{
    /// <summary>The label of the full-rights question's sentence of why the sandbox stopped the command, a plain sentence.</summary>
    public const string WhyLabel = "Why";

    /// <summary>The label of the full-rights question's statement of whose rights the command runs with.</summary>
    public const string RunsAsLabel = "Runs as";

    /// <summary>The label of a write about the owner's exact text (the memory tool's own words).</summary>
    public const string MemoryLabel = "Kept about you and given to the model in every session";

    /// <summary>What the closed card says for a request outside containment that has no "Runs as" of its own.</summary>
    public const string OutsideWords = "Runs outside the sandbox, with every right of your Windows account.";

    private bool _open;

    public ApprovalCard(ApprovalViewModel view)
    {
        ArgumentNullException.ThrowIfNull(view);
        View = view;
        Hero = HeroOf(view);
        PathIndex = Hero >= 0 && string.Equals(view.Fields[Hero].Label, "Diff", StringComparison.Ordinal) ? IndexOf(view, "Path") : -1;
        ReasonIndex = IndexOf(view, WhyLabel);
        RightsIndex = IndexOf(view, RunsAsLabel);
        Facts = [.. view.Fields.Where((_, at) => at != Hero && at != PathIndex && at != ReasonIndex && at != RightsIndex)];
        Title = TitleOf(view);
        Warning = WarningOf(view);
        DetailLines = LinesOf(view, ReasonIndex >= 0);
        SmallLine = ApprovalSmallLine.Of(view);
        _open = !view.IsSmall;
    }

    /// <summary>The small card's one line: what is asked, from facts, never from the model's words.</summary>
    public string SmallLine { get; }

    /// <summary>Whether the small card shows the amber sign: exactly when the session read outside content. Its tooltip is <see cref="Warning"/>.</summary>
    public bool HasSign => Warning.Length > 0;

    /// <summary>The request the card is drawn for.</summary>
    public ApprovalViewModel View { get; }

    /// <summary>The one title, which carries the main point of the question.</summary>
    public string Title { get; }

    /// <summary>The field drawn whole in the block, an index into <see cref="ApprovalViewModel.Fields"/>; -1 when none is.</summary>
    public int Hero { get; }

    /// <summary>Whether the hero's label is drawn above it: for anything but a command, whose title says what it is.</summary>
    public bool ShowsHeroLabel => Hero >= 0 && View.Request.Tool is not ("shell" or "job");

    /// <summary>The path a diff is of, drawn above it; -1 when the hero is no diff.</summary>
    public int PathIndex { get; }

    /// <summary>The field whose value is the line of why, -1 when the line is the app's own sentence.</summary>
    public int ReasonIndex { get; }

    /// <summary>The one line of why and what it means.</summary>
    public string Reason => ReasonIndex >= 0 ? View.Fields[ReasonIndex].Text : View.Sentence;

    /// <summary>The field that says whose rights it runs with; -1 when the Host sent none.</summary>
    public int RightsIndex { get; }

    /// <summary>
    /// The outside-rights line, always in the closed card when the request runs outside containment: the Host's "Runs as" when it sent
    /// one, else the app's words when the reason line does not already say it; empty otherwise.
    /// </summary>
    public string Rights => RightsIndex >= 0
        ? View.Fields[RightsIndex].Text
        : View.IsOutsideContainment && ReasonIndex >= 0 ? OutsideWords : string.Empty;

    /// <summary>The label drawn before <see cref="Rights"/>: the Host's when it sent the line, none for the app's own words.</summary>
    public string RightsLabel => RightsIndex >= 0 ? View.Fields[RightsIndex].Label : string.Empty;

    /// <summary>The warning line, when the session took in outside content; empty otherwise.</summary>
    public string Warning { get; }

    /// <summary>The request's other fields to read, drawn as quiet facts in the closed card.</summary>
    public IReadOnlyList<ApprovalFieldItem> Facts { get; }

    /// <summary>Whether the facts fit on one quiet line, each short; else each has a line of its own.</summary>
    public bool FactsInline => Facts.Count is > 0 and <= 4 && Facts.All(static fact => fact.IsShort) && Facts.Sum(static fact => fact.Label.Length + fact.Text.Length + 3) <= 120;

    /// <summary>What Details holds, as label and value lines, in order; the digest's line is last.</summary>
    public IReadOnlyList<ApprovalCardLine> DetailLines { get; }

    /// <summary>
    /// Whether the card is opened: the whole card with what was under Details. It starts small under "Approval cards: Small" and opened
    /// under Full, and the state is this card's alone.
    /// </summary>
    public bool IsOpen
    {
        get => _open;
        set => SetProperty(ref _open, value);
    }

    /// <summary>Everything the closed card says, in its order: what a test reads for the closed card.</summary>
    public IReadOnlyList<string> ClosedWords =>
    [
        Title,
        .. PathIndex >= 0 ? [View.Fields[PathIndex].Text] : Array.Empty<string>(),
        .. ShowsHeroLabel ? [View.Fields[Hero].Label] : Array.Empty<string>(),
        .. Hero >= 0 ? [View.Fields[Hero].Text] : Array.Empty<string>(),
        Reason,
        .. Rights.Length > 0 ? [(RightsLabel.Length > 0 ? RightsLabel + " " : string.Empty) + Rights] : Array.Empty<string>(),
        .. Warning.Length > 0 ? [Warning] : Array.Empty<string>(),
        .. Facts.Select(static fact => fact.Label + " " + FactValue(fact.Label, fact.Text)),
    ];

    /// <summary>
    /// A fact's value as the closed card's quiet line says it: a time limit the Host gives in milliseconds in the largest exact units
    /// ("2 min", "1 min 30 s", "2 min 0.5 s"), never rounded, and in milliseconds under a second; every other value as received.
    /// </summary>
    public static string FactValue(string label, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!string.Equals(label, "Time limit", StringComparison.Ordinal) || !text.EndsWith(" ms", StringComparison.Ordinal)
            || !long.TryParse(text.AsSpan(0, text.Length - 3), NumberStyles.None, CultureInfo.InvariantCulture, out long ms) || ms < 1000)
        {
            return text;
        }

        List<string> parts = [];
        if (ms / 3_600_000 is var hours and > 0)
        {
            parts.Add(hours.ToString(CultureInfo.CurrentCulture) + " h");
        }

        if (ms % 3_600_000 / 60_000 is var minutes and > 0)
        {
            parts.Add(minutes.ToString(CultureInfo.CurrentCulture) + " min");
        }

        if (ms % 60_000 is var rest and > 0)
        {
            parts.Add((rest / 1000m).ToString("0.###", CultureInfo.CurrentCulture) + " s");
        }

        return string.Join(" ", parts);
    }

    /// <summary>The title for a request (the owner's mockup of 2026-12-13): the question's main point first.</summary>
    public static string TitleOf(ApprovalViewModel view)
    {
        ArgumentNullException.ThrowIfNull(view);
        Contracts.Ipc.ApprovalRequestedBody request = view.Request;
        if (!string.Equals(request.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal))
        {
            return view.Question;
        }

        bool outside = request.Reasons.Contains(AskReason.FullRights) || request.Tier == ContainmentTier.HostControl;
        return request.Tool switch
        {
            "shell" when outside => "Run this outside the sandbox?",
            "job" when outside => "Start this job outside the sandbox?",
            "write" or "edit" when request.Reasons.Contains(AskReason.ProtectedPath) => "Change a protected file?",
            "memory" when IndexOf(view, MemoryLabel) >= 0 => "Remember this about you?",
            "memory" when view.Fields.Any(static field => string.Equals(field.Label, "scope", StringComparison.Ordinal) && string.Equals(field.Text, "user", StringComparison.Ordinal)) => "Change what is kept about you?",
            "memory" => "Change what this folder remembers?",
            "web_download" => "Download this picture?",
            _ => view.Question,
        };
    }

    /// <summary>The warning line (the mockup's "This session read 7 web pages"): what the session read, and what may come of it.</summary>
    public static string WarningOf(ApprovalViewModel view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!view.IsTainted)
        {
            return string.Empty;
        }

        string what = view.Request.Tool switch
        {
            "shell" or "job" => "The command",
            "write" or "edit" => "The change",
            "memory" => "What it keeps",
            _ => "What it asks",
        };
        IReadOnlyList<string> sources = view.Request.TaintSources ?? [];
        int web = sources.Count(static source => source.StartsWith("web:", StringComparison.Ordinal));
        int tools = sources.Count(static source => source.StartsWith("mcp:", StringComparison.Ordinal));
        bool files = sources.Any(static source => source.StartsWith("file:", StringComparison.Ordinal));
        int other = sources.Count - web - tools - sources.Count(static source => source.StartsWith("file:", StringComparison.Ordinal));
        List<string> parts = [];
        if (web > 0)
        {
            parts.Add(Count(web, "website", "websites"));
        }

        if (tools > 0)
        {
            parts.Add(Count(tools, "connected tool", "connected tools"));
        }

        if (files)
        {
            parts.Add("files outside the folder");
        }

        if (other > 0)
        {
            parts.Add(Count(other, "other source", "other sources"));
        }

        return parts.Count == 0
            ? "This session took in outside content. " + what + " may come from it."
            : "This session read " + Join(parts) + ". " + what + " may come from " + (sources.Count == 1 ? "it." : "one of them.");
    }

    private static int HeroOf(ApprovalViewModel view)
    {
        if (view.HeroIndex >= 0)
        {
            return view.HeroIndex;
        }

        string[] labels = view.Request.Tool switch
        {
            "memory" => [MemoryLabel],
            "web_download" => ["Image URL"],
            "preview" => ["Site", "Page", "Script"],
            _ => [],
        };
        return labels.Select(label => IndexOf(view, label)).FirstOrDefault(static index => index >= 0, -1);
    }

    private static List<ApprovalCardLine> LinesOf(ApprovalViewModel view, bool reasonIsHosts)
    {
        List<ApprovalCardLine> lines = [.. view.Details.Select(static field => new ApprovalCardLine(field.Label, field.Text, field.Id))];
        if (reasonIsHosts)
        {
            lines.Add(new("Why you're asked", view.Sentence, "approval.sentence-full"));
        }

        if (view.IsTainted)
        {
            IReadOnlyList<string> sources = view.Request.TaintSources ?? [];
            lines.Add(new("Outside content", sources.Count == 0 ? "Not named by the background service" : string.Join(", ", sources.Select(ApprovalText.Shown)), "approval.sources"));
        }

        lines.Add(new("Covers", view.Covers.StartsWith("Covers ", StringComparison.Ordinal) ? view.Covers["Covers ".Length..] : view.Covers, "approval.covers"));
        lines.Add(new("Digest", view.DigestPrefix, "approval.digest"));
        return lines;
    }

    /// <summary>Where the first field to read with <paramref name="label"/> is in <see cref="ApprovalViewModel.Fields"/>; -1 when none is.</summary>
    private static int IndexOf(ApprovalViewModel view, string label)
    {
        for (int at = 0; at < view.Fields.Count; at++)
        {
            if (string.Equals(view.Fields[at].Label, label, StringComparison.Ordinal))
            {
                return at;
            }
        }

        return -1;
    }

    private static string Count(int count, string one, string many) => count.ToString(CultureInfo.CurrentCulture) + " " + (count == 1 ? one : many);

    private static string Join(List<string> parts) => parts.Count switch
    {
        1 => parts[0],
        _ => string.Join(", ", parts[..^1]) + " and " + parts[^1],
    };
}
