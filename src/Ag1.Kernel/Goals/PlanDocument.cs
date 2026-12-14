using System.Text.Json;
using Ag1.Domain.Canonical;

namespace Ag1.Kernel.Goals;

/// <summary>
/// A goal's plan as the journal keeps it (2026-12-10): its title, steps and shared decisions, as canonical JSON stored as a blob, whether
/// it is a draft, the plan put to the owner or a revision. A plan submitted before drafts existed (title, steps as lines, risks,
/// verification) reads as steps of text alone.
/// </summary>
/// <param name="Title">Its title; null in a draft not yet submitted.</param>
/// <param name="Steps">Its steps in order.</param>
/// <param name="Decisions">The decisions several steps rely on.</param>
internal sealed record PlanDocument(string? Title, IReadOnlyList<PlanStep> Steps, IReadOnlyList<PlanDecision> Decisions)
{
    /// <summary>An empty draft.</summary>
    public static PlanDocument Empty { get; } = new(null, [], []);

    /// <summary>The step <paramref name="id"/>; null when the plan has none.</summary>
    public PlanStep? Step(string id) => Steps.FirstOrDefault(step => string.Equals(step.Id, id, StringComparison.Ordinal));

    /// <summary>The steps that stand: not cancelled.</summary>
    public IEnumerable<PlanStep> Standing => Steps.Where(static step => step.Cancelled is null);

    /// <summary>The plan as canonical JSON.</summary>
    public byte[] Canonical()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            if (Title is not null)
            {
                writer.WriteString("title", Title);
            }

            writer.WriteStartArray("steps");
            foreach (PlanStep step in Steps)
            {
                WriteStep(writer, step);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("decisions");
            foreach (PlanDecision decision in Decisions)
            {
                writer.WriteStartObject();
                writer.WriteString("id", decision.Id);
                writer.WriteString("text", decision.Text);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }

    /// <summary>The plan of <paramref name="json"/>, a plan of either shape; an empty draft when it is not a plan.</summary>
    public static PlanDocument Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            return Parse(document.RootElement);
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    /// <summary>The plan of <paramref name="root"/>.</summary>
    public static PlanDocument Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Empty;
        }

        var steps = new List<PlanStep>();
        int index = 0;
        foreach (JsonElement item in Array(root, "steps"))
        {
            index++;
            steps.Add(item.ValueKind == JsonValueKind.String
                ? new PlanStep(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"S{index}"), item.GetString()!, [], [], null, null, null, [], [], null)
                : new PlanStep(
                    Text(item, "id") ?? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"S{index}"),
                    Text(item, "text") ?? string.Empty,
                    Texts(item, "produces"),
                    Texts(item, "exports"),
                    Text(item, "check"),
                    Text(item, "expect"),
                    Text(item, "verifier"),
                    Texts(item, "after"),
                    Texts(item, "spec"),
                    Text(item, "group"),
                    Text(item, "cancelled")));
        }

        PlanDecision[] decisions = [.. Array(root, "decisions").Select(static item => new PlanDecision(Text(item, "id") ?? string.Empty, Text(item, "text") ?? string.Empty))];
        return new PlanDocument(Text(root, "title"), steps, decisions);
    }

    private static void WriteStep(Utf8JsonWriter writer, PlanStep step)
    {
        writer.WriteStartObject();
        writer.WriteString("id", step.Id);
        writer.WriteString("text", step.Text);
        WriteList(writer, "produces", step.Produces);
        WriteList(writer, "exports", step.Exports);
        WriteText(writer, "check", step.Check);
        WriteText(writer, "expect", step.Expect);
        WriteText(writer, "verifier", step.Verifier);
        WriteList(writer, "after", step.After);
        WriteList(writer, "spec", step.Spec);
        WriteText(writer, "group", step.Group);
        WriteText(writer, "cancelled", step.Cancelled);
        writer.WriteEndObject();
    }

    private static void WriteText(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteList(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        writer.WriteStartArray(name);
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static JsonElement[] Array(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray()] : [];

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string[] Texts(JsonElement item, string name) =>
        [.. Array(item, name).Where(static value => value.ValueKind == JsonValueKind.String).Select(static value => value.GetString()!)];
}
