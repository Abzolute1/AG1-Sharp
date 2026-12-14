using System.Collections.Specialized;
using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Support;

/// <summary>
/// The tests' UI thread: every post runs at once, under a lock, so a view model's state is changed on one thread at a
/// time as on the real dispatcher. Waits are on the view model's own change events, bounded by the test's cancellation,
/// never by a sleep. 2026-12-11: the lock is one for every instance, so that a wait's first look, made on the test's thread,
/// is under it too: made outside it, it met a post halfway ("Collection was modified"), or saw a session added before the
/// collection had said so, and the test asserted before its own handler had run.
/// </summary>
internal sealed class InlineUi : IUiDispatcher
{
    private static readonly Lock Gate = new();

    // The shared lock, as each instance takes it.
    private readonly Lock _gate = Gate;

    // The waits to check after each post; changed and called under the lock only.
    private static Action? watchers;

    public void Post(Action action)
    {
        lock (_gate)
        {
            action();
            watchers?.Invoke();
        }
    }

    /// <summary>
    /// Completes when <paramref name="holds"/> is true, checked now and after every post, under the lock. A change a test hands a
    /// view model is not always on screen when the call returns (2026-12-11): a reread the change started may have asked for the
    /// batch's one pass first, from its own thread, and that pass runs once its post has the lock, after a post of another test.
    /// </summary>
    public static async Task UntilAsync(Func<bool> holds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(holds);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (holds())
            {
                reached.TrySetResult();
            }
        }

        lock (Gate)
        {
            watchers += Check;
            Check();
        }

        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        finally
        {
            lock (Gate)
            {
                watchers -= Check;
            }
        }
    }

    /// <summary>
    /// Reads a view model's state under the same lock as every post, so that a test never enumerates a collection while an
    /// event appends to it (found by the full run at 76295a5: "Collection was modified"; design notes C27).
    /// </summary>
    public T Read<T>(Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_gate)
        {
            return read();
        }
    }

    /// <summary>Completes when <paramref name="holds"/> is true, checked now and after each change of <paramref name="source"/> (C28).</summary>
    public static async Task UntilAsync(INotifyPropertyChanged source, Func<bool> holds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnProperty(object? sender, PropertyChangedEventArgs args)
        {
            if (holds())
            {
                reached.TrySetResult();
            }
        }

        source.PropertyChanged += OnProperty;
        try
        {
            lock (Gate)
            {
                OnProperty(source, new PropertyChangedEventArgs(null));
            }

            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        finally
        {
            source.PropertyChanged -= OnProperty;
        }
    }

    /// <summary>Completes when <paramref name="holds"/> is true of the view model, checked now and after each change.</summary>
    public static async Task UntilAsync(ShellViewModel shell, Func<ShellViewModel, bool> holds, CancellationToken cancellationToken)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (holds(shell))
            {
                reached.TrySetResult();
            }
        }

        void OnProperty(object? sender, PropertyChangedEventArgs args) => Check();
        void OnCollection(object? sender, NotifyCollectionChangedEventArgs args) => Check();
        shell.PropertyChanged += OnProperty;
        shell.Sessions.CollectionChanged += OnCollection;
        try
        {
            lock (Gate)
            {
                Check();
            }

            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        finally
        {
            shell.PropertyChanged -= OnProperty;
            shell.Sessions.CollectionChanged -= OnCollection;
        }
    }

    /// <summary>Completes when <paramref name="holds"/> is true of the task pane, checked now and after each change (C23).</summary>
    public static async Task UntilAsync(Ag1.Desktop.Presentation.TaskPane.TaskViewModel pane, Func<Ag1.Desktop.Presentation.TaskPane.TaskViewModel, bool> holds, CancellationToken cancellationToken)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (holds(pane))
            {
                reached.TrySetResult();
            }
        }

        void OnProperty(object? sender, PropertyChangedEventArgs args) => Check();
        pane.PropertyChanged += OnProperty;
        try
        {
            lock (Gate)
            {
                Check();
            }

            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        finally
        {
            pane.PropertyChanged -= OnProperty;
        }
    }

    /// <summary>Completes when <paramref name="holds"/> is true of the conversation, checked now and after each change.</summary>
    public static async Task UntilAsync(ConversationViewModel conversation, Func<ConversationViewModel, bool> holds, CancellationToken cancellationToken)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (holds(conversation))
            {
                reached.TrySetResult();
            }
        }

        void OnProperty(object? sender, PropertyChangedEventArgs args) => Check();
        void OnCollection(object? sender, NotifyCollectionChangedEventArgs args) => Check();
        conversation.PropertyChanged += OnProperty;
        conversation.Turns.CollectionChanged += OnCollection;
        conversation.Transcript.Blocks.CollectionChanged += OnCollection;
        try
        {
            lock (Gate)
            {
                Check();
            }

            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        finally
        {
            conversation.PropertyChanged -= OnProperty;
            conversation.Turns.CollectionChanged -= OnCollection;
            conversation.Transcript.Blocks.CollectionChanged -= OnCollection;
        }
    }
}
