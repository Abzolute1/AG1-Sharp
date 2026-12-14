using System.Globalization;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>The owner's words about the session's mockups (2026-12-10): an approval, a message about one, and sendPrompt's text in the message box.</summary>
public static class MockupWords
{
    /// <summary>
    /// The owner's message an Approve makes: <c>Approved: mockup NAME, version N.</c>, of nothing but what the Host constrains, the mockup's
    /// name (a slug) and its version. The mockup's title is the model's own words, so it is not put in the owner's mouth.
    /// </summary>
    public static string Approval(string name, int version)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Create(CultureInfo.InvariantCulture, $"Approved: mockup {name}, version {version}.");
    }

    /// <summary>
    /// Whether an Approve is sent at once, as Enter with its words alone in the message box would send them: only when the chat can take a
    /// message (not <paramref name="busy"/>, with a model) and neither Plan nor Goal is armed under the box. Otherwise its words wait in the box,
    /// where the owner's Enter sends them with what is armed, or the owner changes them first.
    /// </summary>
    public static bool ApprovalSentAtOnce(bool busy, bool hasModel, bool planArmed, bool goalArmed) => !busy && hasModel && !planArmed && !goalArmed;

    /// <summary>What the pane says when a Save kept nothing: the mockup was not there to keep, or the file could not be written.</summary>
    public static string NotSaved(string name, int version, string? why = null) =>
        string.Create(CultureInfo.InvariantCulture, $"Mockup {name} version {version} was not saved: {why ?? "it is not shown on the board now. Show it, then save again."}");

    /// <summary>The first words of a message about a mockup: <c>About mockup NAME (version N):</c>.</summary>
    public static string About(string name, int version) => string.Create(CultureInfo.InvariantCulture, $"About mockup {name} (version {version}):");

    /// <summary>A message about <paramref name="reference"/>: its first words, then what the owner wrote, on the next line.</summary>
    public static string Message(MockupReference? reference, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return reference is null ? message : reference.Lead + "\n" + message;
    }

    /// <summary>
    /// What the message box holds once a mockup's sendPrompt put <paramref name="text"/> in it: the text alone when the box is empty or
    /// still holds what the last sendPrompt put there, else what the owner wrote with the text on a line of its own after it.
    /// </summary>
    public static string Composed(string current, string? lastPrompted, string text)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(current) || string.Equals(current, lastPrompted, StringComparison.Ordinal))
        {
            return text;
        }

        return current.EndsWith('\n') || current.EndsWith('\r') ? current + text : current + "\n" + text;
    }

    /// <summary>The row above the message box for a message about a mockup: <c>Mockup home, version 2</c>.</summary>
    public static string Row(MockupReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return string.Create(CultureInfo.InvariantCulture, $"Mockup {reference.Name}, version {reference.Version}");
    }
}
