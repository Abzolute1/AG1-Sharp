using Ag1.Contracts.Ipc;

namespace Ag1.Host.LocalModels.Downloads;

/// <summary>Where a running download is, written by its transfer and read by its ticker and by <c>download.list</c>.</summary>
internal sealed class DownloadLive
{
    private readonly Lock _gate = new();
    private readonly DownloadMeter _meter = new();
    private readonly TimeProvider _time;
    private readonly long _began;
    private DownloadRecord _record;
    private int _fileIndex = 1;
    private long _doneBefore;
    private long _current;
    private long? _currentSize;
    private bool _checking;

    /// <summary>The state of <paramref name="record"/> as it starts.</summary>
    public DownloadLive(DownloadRecord record, TimeProvider time)
    {
        _record = record;
        _time = time;
        _began = time.GetTimestamp();
    }

    /// <summary>The record as it stands.</summary>
    public DownloadRecord Record
    {
        get
        {
            lock (_gate)
            {
                return _record;
            }
        }
    }

    /// <summary>Whether it is fetching or checking bytes, so the ticker reports it.</summary>
    public bool Moving
    {
        get
        {
            lock (_gate)
            {
                return _record.Stage is DownloadStages.Downloading or DownloadStages.Verifying;
            }
        }
    }

    /// <summary>Changes the record (its stage, its files).</summary>
    public DownloadRecord Change(Func<DownloadRecord, DownloadRecord> change)
    {
        lock (_gate)
        {
            _record = change(_record);
            return _record;
        }
    }

    /// <summary>Starts the file <paramref name="index"/> (from 0), after <paramref name="doneBefore"/> bytes of the files before it.</summary>
    public void BeginFile(int index, long doneBefore)
    {
        lock (_gate)
        {
            (_fileIndex, _doneBefore, _current, _currentSize, _checking) = (index + 1, doneBefore, 0, null, false);
        }
    }

    /// <summary>Notes the bytes of the current file so far and its size once known.</summary>
    public void Fetched(long bytes, long? size)
    {
        lock (_gate)
        {
            (_current, _currentSize, _checking) = (bytes, size ?? _currentSize, false);
            _meter.Sample(_time.GetElapsedTime(_began), _doneBefore + bytes);
        }
    }

    /// <summary>Notes the bytes of the current file checked so far.</summary>
    public void Checked(long bytes)
    {
        lock (_gate)
        {
            if (!_checking)
            {
                _meter.Reset();
            }

            (_current, _checking) = (bytes, true);
            _meter.Sample(_time.GetElapsedTime(_began), bytes);
        }
    }

    /// <summary>The download as the wire carries it now.</summary>
    public DownloadBody Body()
    {
        lock (_gate)
        {
            long? total = _checking ? _currentSize : Total(_record, _fileIndex - 1, _currentSize);
            long done = _checking ? _current : _doneBefore + _current;
            bool moving = _record.Stage is DownloadStages.Downloading or DownloadStages.Verifying;
            return DownloadBodies.Body(
                _record,
                done,
                moving ? _meter.BytesPerSecond : 0,
                moving ? _meter.SecondsLeft(total - done) : null,
                _fileIndex,
                total);
        }
    }

    /// <summary>The bytes of every file, the current one's as the server says when the source did not; null while one is unknown.</summary>
    private static long? Total(DownloadRecord record, int current, long? currentSize)
    {
        long sum = 0;
        for (int index = 0; index < record.Files.Count; index++)
        {
            long? size = record.Files[index].Bytes ?? (index == current ? currentSize : null);
            if (size is null)
            {
                return null;
            }

            sum += size.Value;
        }

        return sum;
    }
}
