using System.Globalization;
using System.Text.Json;
using Ag1.Desktop.Presentation.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A plan the model submitted (C26; v11's plan mockup): typeset as a section of the transcript, its title, its numbered steps,
/// and the risks and checks it names. It is read from the <c>submit_plan</c> call's arguments, which are what the Host put to the
/// owner; whether it waits, was accepted or rejected is another part's (the waiting strip). Every word is the model's, shown as
/// text: a link in it is never one.
/// </summary>
public sealed partial class PlanBlock : TranscriptBlock
{
    internal PlanBlock(string turnId, string key)
        : base(turnId, key)
    {
        AutomationId = $"conversation.plan.{turnId}.{key}";
    }

    /// <summary>Its title.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>Its steps, each as styled runs.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<IReadOnlyList<MarkdownRun>> Steps { get; private set; } = [];

    /// <summary>The risks it names.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Risks { get; private set; } = [];

    /// <summary>How its result will be checked.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Checks { get; private set; } = [];

    /// <summary>How many steps it has, for example <c>3 steps</c>.</summary>
    public string StepCount => Steps.Count == 1 ? "1 step" : string.Create(CultureInfo.CurrentCulture, $"{Steps.Count} steps");

    /// <summary>What a screen reader says for the section.</summary>
    public string AutomationName => "Plan: " + Title;

    /// <summary>The automation id of the section.</summary>
    public string AutomationId { get; }

    /// <summary>A plan from a <c>submit_plan</c> call's arguments; false when they are not whole, as when the Host cut them.</summary>
    internal static bool TryRead(string arguments, out (string Title, string[] Steps, string[] Risks, string[] Checks) plan)
    {
        plan = (string.Empty, [], [], []);
        try
        {
            using var document = JsonDocument.Parse(arguments);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("steps", out JsonElement steps) || steps.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            plan = (Text(root, "title"), Texts(steps), Texts(root, "risks"), Texts(root, "verification"));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal void Show((string Title, string[] Steps, string[] Risks, string[] Checks) plan)
    {
        Title = plan.Title.Length > 0 ? plan.Title : "Plan";
        if (!Steps.Select(MarkdownBlock.Plain).SequenceEqual(plan.Steps.Select(static step => MarkdownBlock.Plain(MarkdownInlines.Parse(step))), StringComparer.Ordinal))
        {
            // A step's links are words: the plan section shows text only.
            Steps = [.. plan.Steps.Select(static step => (IReadOnlyList<MarkdownRun>)[.. MarkdownInlines.Parse(step).Select(static run => run with { Target = null })])];
            OnPropertyChanged(nameof(StepCount));
        }

        Risks = plan.Risks;
        Checks = plan.Checks;
        OnPropertyChanged(nameof(AutomationName));
    }

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static string[] Texts(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement values) ? Texts(values) : [];

    private static string[] Texts(JsonElement values) =>
        values.ValueKind == JsonValueKind.Array ? [.. values.EnumerateArray().Where(static value => value.ValueKind == JsonValueKind.String).Select(static value => value.GetString() ?? string.Empty)] : [];
}
