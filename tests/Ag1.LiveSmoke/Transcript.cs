using System.Text.Json;

namespace Ag1.LiveSmoke;

/// <summary>
/// A run's <c>transcript.jsonl</c>: one JSON object per line, each written and flushed as it happens, so that a run that stops half way
/// still leaves what it did. It also keeps every request in memory for the verdicts.
/// </summary>
internal sealed class Transcript : IDisposable
{
    private readonly Lock _gate = new();
    private readonly FileStream _file;
    private readonly List<Exchange> _exchanges = [];

    /// <summary>A new transcript at <paramref name="path"/>; an existing file is not overwritten.</summary>
    public Transcript(string path)
    {
        Path = path;
        _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    }

    /// <summary>Where it is written.</summary>
    public string Path { get; }

    /// <summary>Every request begun so far, in order.</summary>
    public IReadOnlyList<Exchange> Exchanges
    {
        get
        {
            lock (_gate)
            {
                return [.. _exchanges];
            }
        }
    }

    /// <summary>A line as it is written, for tests and the summary.</summary>
    public static string Format(TranscriptLine line) => JsonSerializer.Serialize(line, LiveJson.Default.TranscriptLine);

    /// <summary>The next request, under <paramref name="stage"/>.</summary>
    public Exchange Begin(GateStage stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        lock (_gate)
        {
            var exchange = new Exchange { Index = _exchanges.Count + 1, Scenario = stage.Scenario, Conversation = stage.Conversation };
            _exchanges.Add(exchange);
            return exchange;
        }
    }

    /// <summary>Writes a request once it is over.</summary>
    public void Close(Exchange exchange) => Write(new TranscriptLine("request", Request: exchange));

    /// <summary>Writes one line.</summary>
    public void Write(TranscriptLine line)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(line, LiveJson.Default.TranscriptLine);
        lock (_gate)
        {
            _file.Write(bytes);
            _file.WriteByte((byte)'\n');
            _file.Flush();
        }
    }

    public void Dispose() => _file.Dispose();
}
