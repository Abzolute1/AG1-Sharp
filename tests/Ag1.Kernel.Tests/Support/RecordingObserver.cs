using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Tests.Support;

/// <summary>Remembers the text a session reported while its model was answering.</summary>
internal sealed class RecordingObserver : ISessionObserver
{
    private readonly Lock _gate = new();
    private readonly List<(SessionId Session, TurnId Turn, string Text)> _heard = [];
    private readonly List<string> _tools = [];
    private readonly List<Timing> _timings = [];
    private readonly List<string> _stream = [];
    private readonly List<string> _live = [];

    /// <summary>
    /// What the running line was told (D-P8-65), in order with the retries: <c>waiting</c>, <c>drafting tool target</c> (the target
    /// <c>-</c> while unknown), <c>reading N of M</c>, <c>server away</c> (D-P8-74) and <c>retry N</c>.
    /// </summary>
    public IReadOnlyList<string> Live
    {
        get
        {
            lock (_gate)
            {
                return [.. _live];
            }
        }
    }

    /// <summary>The text and the retries (P13) in the order reported: each text as it came, each retry as <c>retry N</c>.</summary>
    public IReadOnlyList<string> Stream
    {
        get
        {
            lock (_gate)
            {
                return [.. _stream];
            }
        }
    }

    /// <summary>Every timing reported (C18), in order.</summary>
    public IReadOnlyList<Timing> Timings
    {
        get
        {
            lock (_gate)
            {
                return [.. _timings];
            }
        }
    }

    public IReadOnlyList<(SessionId Session, TurnId Turn, string Text)> Heard
    {
        get
        {
            lock (_gate)
            {
                return [.. _heard];
            }
        }
    }

    /// <summary>Every tool call and result reported, as <c>tool summary</c> and <c>tool ok|failed</c>.</summary>
    public IReadOnlyList<string> Tools
    {
        get
        {
            lock (_gate)
            {
                return [.. _tools];
            }
        }
    }

    public System.Collections.Concurrent.ConcurrentQueue<ModelUsageRecorded> Charges { get; } = new();

    public Action? UsageReported { get; init; }

    public void OnUsage(SessionId sessionId, ModelUsageRecorded usage)
    {
        Charges.Enqueue(usage);
        UsageReported?.Invoke();
    }

    public void OnAssistantText(SessionId sessionId, TurnId turnId, string text)
    {
        lock (_gate)
        {
            _heard.Add((sessionId, turnId, text));
            _stream.Add(text);
        }
    }

    public void OnRetry(SessionId sessionId, TurnId turnId, int attempt, long delayMs)
    {
        lock (_gate)
        {
            _stream.Add("retry " + attempt.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _live.Add("retry " + attempt.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public void OnActivity(SessionId sessionId, TurnId turnId, TurnActivity activity)
    {
        lock (_gate)
        {
            _live.Add(activity.State switch
            {
                Ag1.Contracts.Ipc.TurnActivityStates.Waiting => "waiting",
                Ag1.Contracts.Ipc.TurnActivityStates.ServerAway => "server away",
                Ag1.Contracts.Ipc.TurnActivityStates.Reading => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"reading {activity.Processed} of {activity.Total}"),
                _ => $"drafting {activity.Tool} {activity.Target ?? "-"}",
            });
        }
    }

    public void OnModelTiming(SessionId sessionId, TurnId turnId, Timing timing)
    {
        lock (_gate)
        {
            _timings.Add(timing);
        }
    }

    public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary)
    {
        lock (_gate)
        {
            _tools.Add($"{tool} {summary}");
        }
    }

    /// <summary>A call with what it says it is for is recorded as <c>tool summary | description</c>.</summary>
    public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary, string? description)
    {
        lock (_gate)
        {
            _tools.Add(description is null ? $"{tool} {summary}" : $"{tool} {summary} | {description}");
        }
    }

    public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed)
    {
        lock (_gate)
        {
            _tools.Add($"{tool} {(failed ? "failed" : "ok")}");
        }
    }
}
