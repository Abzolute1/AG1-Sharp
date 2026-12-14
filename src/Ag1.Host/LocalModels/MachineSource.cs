using Ag1.Host.LocalModels.Fit;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.LocalModels;

/// <summary>This PC's specification, read at most once every <see cref="Fresh"/>: the free memory changes, the rest does not.</summary>
internal sealed class MachineSource
{
    /// <summary>How long one reading is used.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);

    private readonly Func<MachineFacts> _read;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private (MachineFacts Facts, DateTimeOffset At)? _last;

    /// <summary>A source that reads with <paramref name="read"/>: <see cref="MachineReader.Read"/> in the installed Host, fixed facts in a test.</summary>
    public MachineSource(Func<MachineFacts> read, TimeProvider time)
    {
        _read = read;
        _time = time;
    }

    /// <summary>This PC now.</summary>
    public MachineFacts Facts
    {
        get
        {
            lock (_gate)
            {
                DateTimeOffset now = _time.GetUtcNow();
                if (_last is not { } last || now - last.At >= Fresh)
                {
                    _last = (_read(), now);
                }

                return _last.Value.Facts;
            }
        }
    }

    /// <summary>What this PC can give a model now.</summary>
    public FitBudget Budget => FitBudget.Of(Facts);
}
