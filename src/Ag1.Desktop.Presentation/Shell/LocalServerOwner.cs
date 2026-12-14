using System.Globalization;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The local model server AG1 started, and whether it outlives AG1 (the owner's request of 2026-12-13: "a switch that lets user choose to
/// close or keep server up when you close AG1"). What AG1 starts goes into a job of its own (<see cref="LocalServerJob"/>); with
/// <see cref="Keep"/> off the job ends the whole tree when AG1 closes or dies, as before; with it on the tree runs on.
/// <para>
/// A later run knows the server as its own by <see cref="RecordName"/>, beside the server's settings: each process of the tree by its id,
/// the time it was created and its program, rewritten while the server starts and whenever the switch changes, so it holds after a crash
/// too. A process matches only when all three do, read on an open handle: an id Windows passed to another process never matches, and a
/// server the owner started in a terminal is never in the record, so it is never stopped. A named job was weighed instead: its name is
/// gone from Windows once AG1, its last holder, closes, so a later run could not open it.
/// </para>
/// <para>
/// A kept server a later run finds is held by its open handles; it is put into a job of this run only when it must end with AG1 (the
/// switch is off, or turned off), since each such job nests in the last and Windows allows about a hundred levels. One that cannot join
/// is ended process by process when AG1 closes with the switch off; only a crash then leaves it running.
/// </para>
/// </summary>
public sealed class LocalServerOwner : IDisposable
{
    /// <summary>The record of the server AG1 started, beside its settings.</summary>
    public const string RecordName = "local-server.owned";

    private readonly Lock _gate = new();
    private readonly string _record;
    private readonly List<SafeProcessHandle> _found = [];
    private LocalServerJob? _job;
    private bool _keep;
    private string? _written;

    /// <summary>The owner of the server started from <paramref name="desktopDirectory"/>'s settings, keeping it when AG1 closes if <paramref name="keep"/>.</summary>
    public LocalServerOwner(string desktopDirectory, bool keep)
    {
        ArgumentNullException.ThrowIfNull(desktopDirectory);
        _record = Path.Combine(desktopDirectory, RecordName);
        _keep = keep;
    }

    /// <summary>
    /// Whether the server AG1 started keeps running when AG1 closes or dies. A change holds at once for a server already running, found
    /// from an earlier run included.
    /// </summary>
    public bool Keep
    {
        get => _keep;
        set
        {
            lock (_gate)
            {
                _keep = value;
                if (!value)
                {
                    Contain();
                }

                _ = _job?.Keep(value);
                Note();
            }
        }
    }

    /// <summary>Whether a server AG1 started still runs: any process of its tree.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return Processes().Count > 0;
            }
        }
    }

    /// <summary>
    /// Takes back the server an earlier run started and kept, found by <see cref="RecordName"/>: true when any of its processes still runs.
    /// With the switch off it is put into this run's job, so it ends when AG1 closes.
    /// </summary>
    public bool Adopt()
    {
        lock (_gate)
        {
            foreach ((uint id, long created, string image) in Recorded())
            {
                SafeProcessHandle process = LocalServerJob.Open(id, LocalServerJob.HoldRights);
                if (LocalServerJob.Runs(process) && LocalServerJob.CreatedAt(process) == created && string.Equals(LocalServerJob.ImageOf(process), image, StringComparison.OrdinalIgnoreCase))
                {
                    _found.Add(process);
                }
                else
                {
                    process.Dispose();
                }
            }

            if (!_keep)
            {
                Contain();
            }

            Note();
            return Processes().Count > 0;
        }
    }

    /// <summary>
    /// Takes the process just started (still suspended) as the server: what the last start left ends first, then the process goes into a
    /// new job. False where Windows refused the job; the caller then ends the process itself when AG1 closes.
    /// </summary>
    public bool Take(nint process)
    {
        lock (_gate)
        {
            End();
            _job = LocalServerJob.Create(_keep);
            if (_job is null || !_job.Add(process))
            {
                _job?.Dispose();
                _job = null;
                return false;
            }

            Note();
            return true;
        }
    }

    /// <summary>Writes down the processes of the server now (a launcher's server, once it has started it), so a later run knows them.</summary>
    public void Note()
    {
        lock (_gate)
        {
            var lines = new List<string>();
            foreach (uint id in Processes())
            {
                using SafeProcessHandle process = LocalServerJob.Open(id, LocalServerJob.QueryLimitedInformation);
                if (LocalServerJob.CreatedAt(process) is { } created && LocalServerJob.ImageOf(process) is { } image)
                {
                    lines.Add(string.Create(CultureInfo.InvariantCulture, $"{id}\t{created}\t{image}"));
                }
            }

            string text = lines.Count == 0 ? string.Empty : "# The local model server AG1 started: process id, created (file time), program.\n" + string.Join('\n', lines) + "\n";
            if (string.Equals(text, _written, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                if (text.Length == 0)
                {
                    File.Delete(_record);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_record)!);
                    File.WriteAllText(_record, text);
                }

                _written = text;
            }
            catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
            {
                // Tried again at the next note.
            }
        }
    }

    /// <summary>Stops the server AG1 started, now, whatever the switch says; true when one was running. Nothing else is touched.</summary>
    public bool Stop()
    {
        lock (_gate)
        {
            bool running = Processes().Count > 0;
            End();
            Note();
            return running;
        }
    }

    /// <summary>AG1 closes: the server runs on when kept, and is ended otherwise.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_keep)
            {
                Note();
                _job?.Dispose();
                _job = null;
                Release();
                return;
            }

            // The job's last handle: Windows ends its processes as it closes.
            _job?.Dispose();
            _job = null;
            foreach (SafeProcessHandle loose in _found)
            {
                _ = LocalServerJob.End(loose);
            }

            Release();
            _written = null;
            Note();
        }
    }

    /// <summary>The processes of the server: those in this run's job, and those found from an earlier run that still run.</summary>
    private List<uint> Processes()
    {
        var ids = new List<uint>(_job?.ProcessIds() ?? []);
        foreach (SafeProcessHandle found in _found.Where(static found => LocalServerJob.Runs(found)))
        {
            uint id = LocalServerJob.IdOf(found);
            if (id != 0 && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>Puts the server found from an earlier run into this run's job, so it ends with AG1; what cannot join stays held.</summary>
    private void Contain()
    {
        if (_found.Count == 0)
        {
            return;
        }

        _job ??= LocalServerJob.Create(_keep);
        if (_job is null)
        {
            return;
        }

        foreach (SafeProcessHandle found in _found.ToArray())
        {
            if (!LocalServerJob.Runs(found) || _job.Add(found))
            {
                _ = _found.Remove(found);
                found.Dispose();
            }
        }
    }

    /// <summary>Ends every process of the server and lets the job go.</summary>
    private void End()
    {
        Contain();
        _ = _job?.Stop();
        _job?.Dispose();
        _job = null;
        foreach (SafeProcessHandle loose in _found)
        {
            _ = LocalServerJob.End(loose);
        }

        Release();
    }

    private void Release()
    {
        foreach (SafeProcessHandle found in _found)
        {
            found.Dispose();
        }

        _found.Clear();
    }

    /// <summary>The processes the record names; none when it is missing or unreadable.</summary>
    private List<(uint Id, long Created, string Image)> Recorded()
    {
        var recorded = new List<(uint, long, string)>();
        try
        {
            foreach (string line in File.ReadLines(_record))
            {
                string[] parts = line.Split('\t');
                if (parts.Length == 3
                    && uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint id)
                    && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long created)
                    && Path.IsPathFullyQualified(parts[2]))
                {
                    recorded.Add((id, created, parts[2]));
                }
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            // No record: nothing of AG1's runs.
        }

        return recorded;
    }
}
