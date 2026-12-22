using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// UI Automation through <c>IUIAutomation</c> (P6.5; plan revision 70, C7), and the tests' only way of waiting: every
/// wait re-checks its condition after each automation event (a window opened, the tree or a name changed, the focus
/// moved), bounded by a timeout and the test's cancellation. Nothing here sleeps.
/// </summary>
internal sealed class Uia : IDisposable, IUIAutomationEventHandler, IUIAutomationStructureChangedEventHandler, IUIAutomationPropertyChangedEventHandler, IUIAutomationFocusChangedEventHandler
{
    private readonly Lock _gate = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Uia()
    {
        Automation = (IUIAutomation)new CUIAutomation();
        Root = Automation.GetRootElement();
        Snapshot = Automation.CreateCacheRequest();
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId);
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_NamePropertyId);
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_ControlTypePropertyId);
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_IsKeyboardFocusablePropertyId);
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId);
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_IsEnabledPropertyId);
        Snapshot.AddProperty(UIA_PROPERTY_ID.UIA_FrameworkIdPropertyId);
        Layout = Snapshot.Clone();
        Layout.AddProperty(UIA_PROPERTY_ID.UIA_BoundingRectanglePropertyId);
        Automation.AddAutomationEventHandler(UIA_EVENT_ID.UIA_Window_WindowOpenedEventId, Root, TreeScope.TreeScope_Children, null!, this);
        Automation.AddFocusChangedEventHandler(null!, this);
    }

    /// <summary>The UI Automation client.</summary>
    public IUIAutomation Automation { get; }

    /// <summary>Properties returned together by each tree search. The request is reusable, the results are read anew.</summary>
    internal IUIAutomationCacheRequest Snapshot { get; }

    /// <summary>Also collect bounds with the other properties for layout measurements, within the caller's DPI context.</summary>
    internal IUIAutomationCacheRequest Layout { get; }

    /// <summary>Read a fresh snapshot if UI Automation lost the tree or timed out enumerating it during a layout change.</summary>
    internal IUIAutomationElementArray ReadTree(IUIAutomationElement root, IUIAutomationCondition condition, bool layout)
    {
        IUIAutomationCacheRequest properties = layout ? Layout : Snapshot;
        try
        {
            return root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, properties);
        }
        catch (Exception changed) when (changed is System.Runtime.InteropServices.COMException or TimeoutException
            && changed.HResult is unchecked((int)0x80040201) or unchecked((int)0x80131505))
        {
            // Only the read is repeated, once. An input, scroll or invocation is never replayed here.
            return root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, properties);
        }
    }

    /// <summary>The desktop's root element.</summary>
    public IUIAutomationElement Root { get; }

    /// <summary>Starts watching a window's subtree for structure, name, enabled and scroll changes.</summary>
    public unsafe void Watch(IUIAutomationElement window)
    {
        Automation.AddStructureChangedEventHandler(window, TreeScope.TreeScope_Subtree, null!, this);
        // A scroll that brings nothing on or off the screen changes only the scroll position, so that is watched too (C40).
        UIA_PROPERTY_ID[] properties = [UIA_PROPERTY_ID.UIA_NamePropertyId, UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId, UIA_PROPERTY_ID.UIA_IsEnabledPropertyId, UIA_PROPERTY_ID.UIA_ScrollVerticalScrollPercentPropertyId];
        fixed (UIA_PROPERTY_ID* first = properties)
        {
            Automation.AddPropertyChangedEventHandlerNativeArray(window, TreeScope.TreeScope_Subtree, null!, this, first, properties.Length);
        }
    }

    /// <summary>
    /// Stops watching what <see cref="Watch"/> watched: a client listening to a whole window's tree makes the app raise an event for every
    /// element a scroll brings in or out, which a reader without such a client never pays for, so a test that times frames stops first.
    /// </summary>
    public void Unwatch(IUIAutomationElement window)
    {
        Automation.RemoveStructureChangedEventHandler(window, this);
        Automation.RemovePropertyChangedEventHandler(window, this);
    }

    /// <summary>
    /// The first non-null value of <paramref name="probe"/>, checked now and after each automation event.
    /// </summary>
    /// <exception cref="TimeoutException">No event made it non-null within <paramref name="timeout"/>.</exception>
    public async Task<T> UntilAsync<T>(Func<T?> probe, TimeSpan timeout, string what, CancellationToken cancellationToken)
        where T : class
        => await TryUntilAsync(probe, timeout, cancellationToken)
            ?? throw new TimeoutException($"No automation event brought {what} within {timeout.TotalSeconds:F0} s.");

    /// <summary>Wait for an intermediate condition. A missed event deadline returns null. Cancellation and probe failures propagate.</summary>
    public async Task<T?> TryUntilAsync<T>(Func<T?> probe, TimeSpan timeout, CancellationToken cancellationToken)
        where T : class
    {
        long started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            Task signal;
            lock (_gate)
            {
                signal = _changed.Task;
            }

            try
            {
                if (probe() is { } found)
                {
                    return found;
                }
            }
            catch (System.Runtime.InteropServices.COMException error) when (error.HResult == unchecked((int)0x80131505)
                && TimeProvider.System.GetElapsedTime(started) < timeout)
            {
                // UIA may time out enumerating a tree that was just replaced. Re-read the
                // current tree within the same deadline. Never repeat an input action.
                cancellationToken.ThrowIfCancellationRequested();
                continue;
            }

            TimeSpan left = timeout - TimeProvider.System.GetElapsedTime(started);
            if (left <= TimeSpan.Zero)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }

            try
            {
                await signal.WaitAsync(left, cancellationToken);
            }
            catch (TimeoutException)
            {
                // The last check, after the time ran out, decides.
            }
        }
    }

    public void Dispose() => Automation.RemoveAllEventHandlers();

    void IUIAutomationEventHandler.HandleAutomationEvent(IUIAutomationElement sender, UIA_EVENT_ID eventId) => Pulse();

    unsafe void IUIAutomationStructureChangedEventHandler.HandleStructureChangedEvent(IUIAutomationElement sender, StructureChangeType changeType, Windows.Win32.System.Com.SAFEARRAY* runtimeId) => Pulse();

    void IUIAutomationPropertyChangedEventHandler.HandlePropertyChangedEvent(IUIAutomationElement sender, UIA_PROPERTY_ID propertyId, object newValue) => Pulse();

    void IUIAutomationFocusChangedEventHandler.HandleFocusChangedEvent(IUIAutomationElement sender) => Pulse();

    private void Pulse()
    {
        TaskCompletionSource fired;
        lock (_gate)
        {
            fired = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        fired.TrySetResult();
    }
}
