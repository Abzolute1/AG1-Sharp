using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;

namespace Ag1.Kernel;

/// <summary>
/// Receives what happens in a session while it happens and is not journaled: the model's text as it streams.
/// Calls come from the session's own task and must return at once. Everything durable is read from the journal
/// instead, so an observer that misses a call has lost nothing that matters.
/// </summary>
public interface ISessionObserver
{
    /// <summary>The model produced more text.</summary>
    void OnAssistantText(SessionId sessionId, TurnId turnId, string text);

    /// <summary>The model produced more reasoning (plan revision 74, C17). An observer that shows no reasoning ignores it.</summary>
    void OnAssistantThinking(SessionId sessionId, TurnId turnId, string text)
    {
    }

    /// <summary>
    /// The server measured the request again (plan revision 75, C18): its figures so far, cumulative. An observer that shows
    /// no speed ignores it.
    /// </summary>
    void OnModelTiming(SessionId sessionId, TurnId turnId, Timing timing)
    {
    }

    /// <summary>
    /// The answer to the request so far is withdrawn: the request failed and is sent again as <paramref name="attempt"/> after
    /// <paramref name="delayMs"/> milliseconds (audit 2026-12-02, P13). An observer that showed the text clears it.
    /// </summary>
    void OnRetry(SessionId sessionId, TurnId turnId, int attempt, long delayMs)
    {
    }

    /// <summary>
    /// What the model is doing that the text and reasoning do not show (D-P8-65): a request was sent and nothing has come back yet, or
    /// it is writing a tool call. Not journaled; an observer that shows no running line ignores it, and <see cref="OnRetry"/> withdraws it.
    /// </summary>
    void OnActivity(SessionId sessionId, TurnId turnId, TurnActivity activity)
    {
    }

    /// <summary>
    /// A request was compiled and journaled, about to leave (context pass 2B): what it holds by kind, the working memory it was compiled
    /// under, and the rewrite it made, if any. An observer that shows no context panel ignores it; the journal holds the same.
    /// </summary>
    void OnContextCompiled(SessionId sessionId, Ag1.Contracts.Events.ContextCompiled compiled, Ag1.Contracts.Events.ContextRebased? rebased)
    {
    }

    /// <summary>A tool call of the model's answer is about to be handled.</summary>
    /// <param name="sessionId">The session.</param>
    /// <param name="turnId">The turn.</param>
    /// <param name="tool">The tool the model named.</param>
    /// <param name="summary">The one argument that says most about the call, such as a path or a command; empty when the call is not usable.</param>
    void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary);

    /// <summary>
    /// A tool call of the model's answer is about to be handled, with what it says it is for (a shell call's description, 2026-12-03).
    /// An observer that shows no description is told as by the overload without it.
    /// </summary>
    void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary, string? description) =>
        OnToolCall(sessionId, turnId, tool, summary);

    /// <summary>The call that was announced last has its result.</summary>
    /// <param name="sessionId">The session.</param>
    /// <param name="turnId">The turn.</param>
    /// <param name="tool">The tool the model named.</param>
    /// <param name="failed">Whether the model is told the call failed, was denied or did not run.</param>
    void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed);

    /// <summary>
    /// The call that was announced last has its result, with the web pages it drew on (plan revision 76, C21). An observer
    /// that shows no pages is told as by the overload without them.
    /// </summary>
    void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed, IReadOnlyList<WebPageSource> sources) =>
        OnToolResult(sessionId, turnId, tool, failed);

    /// <summary>
    /// A request of the session was answered and counted (the cost meter of 2026-12-03), once its record is in the journal. An observer
    /// that shows no usage ignores it.
    /// </summary>
    void OnUsage(SessionId sessionId, Ag1.Contracts.Events.ModelUsageRecorded usage)
    {
    }

    /// <summary>
    /// An Ultra turn moved on (parallel subagents of 2026-12-03): its step, and one line of what happens now. An observer that shows no
    /// such account ignores it.
    /// </summary>
    void OnUltra(SessionId sessionId, TurnId turnId, UltraNotice notice)
    {
    }

    /// <summary>
    /// A turn ended failed (2026-12-13): its code, the sentence the person is shown, and the exception that ended it, for the Host's log.
    /// The journal records only that it failed; an observer that keeps no log ignores it.
    /// </summary>
    void OnTurnFailed(SessionId sessionId, TurnId turnId, Ag1.Domain.Errors.ErrorCode code, string said, Exception cause)
    {
    }
}
