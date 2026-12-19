using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What the Host's answer to a sent prompt says that the turns do not, in the person's words (moved out of the conversation's view model, v11).</summary>
internal static class TurnNotices
{
    /// <summary>Said of a turn that failed with a code that has no sentence of its own.</summary>
    internal const string EndedEarly = "The reply stopped early because of a problem. Send again; if it keeps happening, restart AG1 Sharp.";

    /// <summary>What the Host's answer to a sent prompt says that the turns do not.</summary>
    internal static string? Of(TurnResultBody result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.BlockedOnApproval)
        {
            return "An action needed approval and was not approved, so the background service denied it.";
        }

        // A failed turn always says why (2026-12-13, after a turn that said only "The turn failed."): plain words with what to do, the
        // background service's own words when the code has no sentence of its own, and the code last, for whoever looks it up.
        return result.ErrorCode is { } code ? $"{Explained(code) ?? Said(code, result.ErrorMessage)} ({code})" : null;
    }

    /// <summary>The turn was recorded but failed before the requested goal existed.</summary>
    internal static string NotStarted(TurnResultBody result, bool plan)
    {
        string opening = plan ? "The plan did not start." : "The goal did not start.";
        if (result.ErrorCode is "AG1-TOL-019")
        {
            return opening + " AG1 could not check this workspace. Check folder access and try again. (AG1-TOL-019)";
        }

        return Of(result) is { } reason ? opening + " " + reason : opening;
    }

    /// <summary>Said of a turn a fault of AG1 Sharp itself stopped, when the background service gave no words of it.</summary>
    internal const string Fault = "A fault in AG1 Sharp itself stopped this turn. Send again; if it keeps happening, restart AG1 Sharp.";

    /// <summary>
    /// The sentence of a code that has none in <see cref="Explained"/>: the background service's sentence for it when it has one, else what it
    /// said of this turn, with ids and codes taken out; a fault of AG1 Sharp itself is never said to have changed nothing.
    /// </summary>
    private static string Said(string code, string? message)
    {
        string said = HostRefusals.Scrub(message);
        if (string.Equals(code, Ag1.Domain.Errors.ErrorCodes.Unspecified.Value, StringComparison.Ordinal))
        {
            return said.Length == 0 ? Fault : said + " If it keeps happening, restart AG1 Sharp.";
        }

        string mapped = HostRefusals.Words(code, message: null, EndedEarly);
        return !string.Equals(mapped, EndedEarly, StringComparison.Ordinal) || said.Length == 0
            ? mapped
            : "The reply stopped early. " + said + " Send again; if it keeps happening, restart AG1 Sharp.";
    }

    /// <summary>
    /// What a provider's code means for the person, for the codes a first run meets (plan revision 138: the owner saw only
    /// "The turn ended with AG1-PRV-014" when their local server was not running); null for the others.
    /// </summary>
    private static string? Explained(string code) => code switch
    {
        "AG1-PRV-014" => "The model server could not be reached. Check the selected model’s server address and make sure its server is running, then send again.",
        "AG1-PRV-021" => "The model server did not answer in time. Send again, or check that it is not busy with another request.",
        "AG1-PRV-020" => "The model provider refused the key. Check it in Settings under Models.",
        "AG1-PRV-013" => "No key is stored for this provider. Add it in Settings under Models.",
        "AG1-PRV-018" => "The model provider is at capacity. Send again in a moment.",
        _ => null,
    };
}
