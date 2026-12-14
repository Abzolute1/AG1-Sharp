using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Dispatching;

namespace Ag1.Desktop.Hosting;

/// <summary>Posts view-model changes to the window's dispatcher queue; on the UI thread itself they run at once.</summary>
internal sealed class DispatcherQueueUi(DispatcherQueue queue) : IUiDispatcher
{
    public void Post(Action action)
    {
        if (queue.HasThreadAccess)
        {
            action();
        }
        else
        {
            queue.TryEnqueue(() => action());
        }
    }
}
