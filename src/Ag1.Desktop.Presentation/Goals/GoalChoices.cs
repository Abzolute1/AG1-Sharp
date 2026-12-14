using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// The goal choices the owner made, remembered per folder (row D-P8-87): a small file of its own beside the panel's, read once and
/// written on each change. A missing or unreadable file reads as the defaults; a write that fails is let go, since the composer works
/// the same without it.
/// </summary>
public sealed class GoalChoices
{
    private readonly string? _file;
    private readonly Dictionary<string, GoalChoice> _folders = new(StringComparer.Ordinal);

    private GoalChoices(string? file) => _file = file;

    /// <summary>The file in <paramref name="dataDirectory"/>'s desktop folder.</summary>
    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "desktop", "goals.json");

    /// <summary>What <paramref name="file"/> holds, or nothing; null keeps the choices in memory only.</summary>
    public static GoalChoices Load(string? file)
    {
        var choices = new GoalChoices(file);
        if (file is null || !File.Exists(file))
        {
            return choices;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (JsonProperty folder in document.RootElement.EnumerateObject())
            {
                JsonElement one = folder.Value;
                choices._folders[folder.Name] = new GoalChoice(
                    Text(one, "criteria"),
                    Text(one, "preset") is { Length: > 0 } preset ? preset : GoalPreset.Standard.Key,
                    new GoalBudgetBody(Number(one, "tokens", GoalPreset.Defaults.Tokens), Number(one, "wallClockMs", GoalPreset.Defaults.WallClockMs), Count(Number(one, "toolCalls", GoalPreset.Defaults.ToolCalls)), Count(Number(one, "modelRequests", GoalPreset.Defaults.ModelRequests))));
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // The defaults.
            choices._folders.Clear();
        }

        return choices;
    }

    /// <summary>The choice last made for the folder <paramref name="workspace"/>; the default for one never chosen for.</summary>
    public GoalChoice For(string? workspace) => For(workspace, priced: true);

    /// <summary>
    /// The choice last made for the folder <paramref name="workspace"/>; for one never chosen for, the Host's rule for the session's model
    /// (row D-P8-115): Standard when it is <paramref name="priced"/>, No limit when it costs nothing.
    /// </summary>
    public GoalChoice For(string? workspace, bool priced) => workspace is not null && _folders.TryGetValue(workspace, out GoalChoice? choice) ? choice : GoalChoice.DefaultFor(priced);

    /// <summary>Remembers <paramref name="choice"/> for the folder <paramref name="workspace"/>.</summary>
    public void Set(string? workspace, GoalChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        // A default looked at and left as it was stays the Host's rule, which follows the model (row D-P8-115).
        if (workspace is null || (choice.IsDefault && (choice == GoalChoice.DefaultFor(priced: true) || choice == GoalChoice.DefaultFor(priced: false))))
        {
            return;
        }

        _folders[workspace] = choice with { IsDefault = false };
        Save();
    }

    private static string Text(JsonElement one, string name) =>
        one.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    /// <summary>A number of the file: null where it says null, which is no limit (row D-P8-115); <paramref name="fallback"/> where it says nothing readable.</summary>
    private static long? Number(JsonElement one, string name, long? fallback) =>
        !one.TryGetProperty(name, out JsonElement value) ? fallback
        : value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number
        : fallback;

    private static int? Count(long? number) => number is { } value ? (int)Math.Clamp(value, int.MinValue, int.MaxValue - 1) : null;

    private static void Write(Utf8JsonWriter writer, string name, long? number)
    {
        if (number is { } value)
        {
            writer.WriteNumber(name, value);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private void Save()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                foreach ((string folder, GoalChoice choice) in _folders.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartObject(folder);
                    writer.WriteString("criteria", choice.Criteria);
                    writer.WriteString("preset", choice.Preset);
                    Write(writer, "tokens", choice.Custom.Tokens);
                    Write(writer, "wallClockMs", choice.Custom.WallClockMs);
                    Write(writer, "toolCalls", choice.Custom.ToolCalls);
                    Write(writer, "modelRequests", choice.Custom.ModelRequests);
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, Encoding.UTF8.GetString(buffer.ToArray()));
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // Not kept; the composer works the same.
        }
    }
}
