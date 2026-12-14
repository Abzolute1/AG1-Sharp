namespace Ag1.Desktop.Presentation.Shell;

/// <summary>Posts work to the UI thread; the WinUI app posts to its dispatcher queue, and the tests run it inline.</summary>
public interface IUiDispatcher
{
    /// <summary>Runs <paramref name="action"/> on the UI thread, later or now.</summary>
    void Post(Action action);
}
