namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// A page's read on an event, one at a time: events that come while one read is on its way make one more read after it, not one each.
/// The read is the page's own, and says what goes wrong in its own way.
/// </summary>
internal sealed class ReadAgain(Func<Task> read)
{
    private readonly Lock _gate = new();
    private bool _reading;
    private bool _again;

    /// <summary>Reads now, or once more after the read on its way.</summary>
    public void Ask()
    {
        lock (_gate)
        {
            if (_reading)
            {
                _again = true;
                return;
            }

            _reading = true;
        }

        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (true)
        {
            await read().ConfigureAwait(false);
            lock (_gate)
            {
                if (!_again)
                {
                    _reading = false;
                    return;
                }

                _again = false;
            }
        }
    }
}
