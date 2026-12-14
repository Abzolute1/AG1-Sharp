using System.Globalization;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Tests.Egress.Support;

/// <summary>
/// A ledger that writes each record as one line of text, in order, and numbers requests from 1 as the Kernel's
/// does. It stands where the session's journal would, so a test reads what the Host recorded and in which order.
/// </summary>
internal sealed class RecordingLedger : IEgressLedger
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];
    private int _last;

    /// <summary>Every record so far, in order.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    /// <summary>Completed records: the digest of the response each named, in order.</summary>
    public List<Sha256Digest> Responses { get; } = [];

    /// <summary>Requested records: the digest of the URL each named, in order.</summary>
    public List<Sha256Digest> Urls { get; } = [];

    public ValueTask<int> RequestedAsync(string method, string origin, Sha256Digest urlSha256, long bodyBytes, Sha256Digest? bodySha256)
    {
        lock (_gate)
        {
            int seq = ++_last;
            Urls.Add(urlSha256);
            _lines.Add(string.Create(CultureInfo.InvariantCulture, $"requested {seq} {method} {origin} body:{bodyBytes}{(bodySha256 is null ? string.Empty : " " + bodySha256)}"));
            return ValueTask.FromResult(seq);
        }
    }

    public ValueTask DeniedAsync(int requestSeq, string reason, string? address)
    {
        Add(string.Create(CultureInfo.InvariantCulture, $"denied {requestSeq} {reason}{(address is null ? string.Empty : " " + address)}"));
        return ValueTask.CompletedTask;
    }

    public ValueTask CompletedAsync(int requestSeq, string origin, int status, string remoteAddress, Sha256Digest responseSha256, long responseBytes, bool truncated)
    {
        lock (_gate)
        {
            Responses.Add(responseSha256);
            _lines.Add(string.Create(CultureInfo.InvariantCulture, $"completed {requestSeq} {origin} {status} {remoteAddress} bytes:{responseBytes}{(truncated ? " truncated" : string.Empty)}"));
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask FailedAsync(int requestSeq, string errorCode)
    {
        Add(string.Create(CultureInfo.InvariantCulture, $"failed {requestSeq} {errorCode}"));
        return ValueTask.CompletedTask;
    }

    private void Add(string line)
    {
        lock (_gate)
        {
            _lines.Add(line);
        }
    }
}
