using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>What a UI Automation element reports, read once into managed values.</summary>
/// <param name="Native">The element.</param>
/// <param name="AutomationId">Its automation id, empty when it has none.</param>
/// <param name="Name">Its name, empty when it has none.</param>
/// <param name="ControlType">Its control type.</param>
/// <param name="Focusable">Whether it takes keyboard focus.</param>
/// <param name="Offscreen">Whether it is off screen or collapsed.</param>
/// <param name="Enabled">Whether it is enabled.</param>
/// <param name="Framework">The UI framework that provides it: <c>XAML</c> for the app's own controls, <c>Win32</c> for the
/// window frame Windows draws around them.</param>
internal sealed record Element(IUIAutomationElement Native, string AutomationId, string Name, UIA_CONTROLTYPE_ID ControlType, bool Focusable, bool Offscreen, bool Enabled, string Framework)
{
    /// <summary>The control types a user acts on; each must carry an automation id and a name (contract 8).</summary>
    public static readonly UIA_CONTROLTYPE_ID[] Interactive =
    [
        UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId, UIA_CONTROLTYPE_ID.UIA_CheckBoxControlTypeId, UIA_CONTROLTYPE_ID.UIA_ComboBoxControlTypeId,
        UIA_CONTROLTYPE_ID.UIA_EditControlTypeId, UIA_CONTROLTYPE_ID.UIA_HyperlinkControlTypeId, UIA_CONTROLTYPE_ID.UIA_ListControlTypeId,
        UIA_CONTROLTYPE_ID.UIA_ListItemControlTypeId, UIA_CONTROLTYPE_ID.UIA_MenuItemControlTypeId, UIA_CONTROLTYPE_ID.UIA_RadioButtonControlTypeId,
        UIA_CONTROLTYPE_ID.UIA_SliderControlTypeId, UIA_CONTROLTYPE_ID.UIA_SpinnerControlTypeId, UIA_CONTROLTYPE_ID.UIA_TabItemControlTypeId,
    ];

    /// <summary>Whether a user acts on it: an interactive control type, or anything that takes the focus.</summary>
    public bool IsInteractive => Focusable || Interactive.Contains(ControlType);

    /// <summary>Whether the app authored it, as opposed to the title bar and frame Windows provides (contract 8's scope).</summary>
    public bool IsApps => string.Equals(Framework, "XAML", StringComparison.Ordinal);

    /// <summary>Reads an element.</summary>
    public static Element Of(IUIAutomationElement native) => new(
        native,
        Text(native.CurrentAutomationId),
        Text(native.CurrentName),
        native.CurrentControlType,
        native.CurrentIsKeyboardFocusable,
        native.CurrentIsOffscreen,
        native.CurrentIsEnabled,
        Text(native.CurrentFrameworkId));

    /// <summary>Reads a single search result from <see cref="Uia.Snapshot"/>. Actions still target the live control.</summary>
    internal static Element Cached(IUIAutomationElement native) => new(
        native,
        Text(native.CachedAutomationId),
        Text(native.CachedName),
        native.CachedControlType,
        native.CachedIsKeyboardFocusable,
        native.CachedIsOffscreen,
        native.CachedIsEnabled,
        Text(native.CachedFrameworkId));

    /// <summary>UI Automation's "element not available": the element left the tree after it was found.</summary>
    private const int ElementNotAvailable = unchecked((int)0x80040201);

    /// <summary>
    /// Every element under <paramref name="root"/>, in tree order, that is on screen. One that leaves the tree while it is
    /// read is not there: the change that removed it raises an event, and the caller's wait reads the tree again.
    /// </summary>
    public static IReadOnlyList<Element> Visible(Uia uia, IUIAutomationElement root) =>
        Visible(uia, root, uia.Automation.CreateTrueCondition());

    private static List<Element> Visible(Uia uia, IUIAutomationElement root, IUIAutomationCondition condition)
    {
        IUIAutomationElementArray found;
        try
        {
            found = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, uia.Snapshot);
        }
        catch (System.Runtime.InteropServices.COMException changed) when (changed.HResult == ElementNotAvailable)
        {
            // The whole snapshot can go stale just as the pending bubble is replaced by a saved picture.
            // Retry the read once. No UI action is repeated and a missing window still fails.
            found = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, uia.Snapshot);
        }
        var elements = new List<Element>(found.Length);
        for (int index = 0; index < found.Length; index++)
        {
            try
            {
                Element element = Cached(found.GetElement(index));
                if (!element.Offscreen)
                {
                    elements.Add(element);
                }
            }
            catch (System.Runtime.InteropServices.COMException gone) when (gone.HResult == ElementNotAvailable)
            {
                // Removed while it was read.
            }
        }

        return elements;
    }

    /// <summary>The visible element with <paramref name="automationId"/>, or null.</summary>
    public static Element? Find(Uia uia, IUIAutomationElement root, string automationId) =>
        // Ask UI Automation to narrow the query before crossing the process boundary for
        // each property. Inspect all matches since a cached page can have a hidden copy.
        Visible(uia, root, uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId))
            .FirstOrDefault(element => string.Equals(element.AutomationId, automationId, StringComparison.Ordinal));

    /// <summary>Its help text, read when asked: a tooltip's words the app gives UI Automation too.</summary>
    public string HelpText => Text(Native.CurrentHelpText);

    /// <summary>Invokes a button.</summary>
    public void Invoke() => ((IUIAutomationInvokePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId)).Invoke();

    /// <summary>Gives the element the keyboard focus.</summary>
    public void Focus() => Native.SetFocus();

    /// <summary>Whether the element has the keyboard focus now, read when asked.</summary>
    public bool HasKeyboardFocus => Native.CurrentHasKeyboardFocus;

    /// <summary>Selects a radio button or a list item.</summary>
    public void Select() => ((IUIAutomationSelectionItemPattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_SelectionItemPatternId)).Select();

    /// <summary>Closes a disclosure.</summary>
    public void Collapse() => ((IUIAutomationExpandCollapsePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ExpandCollapsePatternId)).Collapse();

    /// <summary>Opens the disclosure.</summary>
    public void Expand() => ((IUIAutomationExpandCollapsePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ExpandCollapsePatternId)).Expand();

    /// <summary>Sets a text field's text through the Value pattern, as a screen reader's typing would, without a key (v11, stage C).</summary>
    public unsafe void SetValue(string text)
    {
        nint value = System.Runtime.InteropServices.Marshal.StringToBSTR(text);
        try
        {
            ((IUIAutomationValuePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId)).SetValue(new Windows.Win32.Foundation.BSTR((char*)value));
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeBSTR(value);
        }
    }

    /// <summary>Moves a slider to <paramref name="value"/> through the RangeValue pattern, as a screen reader would (v11, stage D).</summary>
    public void SetRange(double value) => ((IUIAutomationRangeValuePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_RangeValuePatternId)).SetValue(value);

    /// <summary>A slider's value through the RangeValue pattern.</summary>
    public double RangeValue => ((IUIAutomationRangeValuePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_RangeValuePatternId)).CurrentValue;

    /// <summary>An element's value in words through the Value pattern, such as a slider's level.</summary>
    public string ValueText => Text(((IUIAutomationValuePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId)).CurrentValue);

    /// <summary>Whether an expander is open.</summary>
    public bool IsExpanded => ((IUIAutomationExpandCollapsePattern)Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ExpandCollapsePatternId)).CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Expanded;

    /// <summary>The string a property returned; the caller owns the BSTR and frees it.</summary>
    internal static unsafe string Text(Windows.Win32.Foundation.BSTR value)
    {
        string text = value.ToString() ?? string.Empty;
        System.Runtime.InteropServices.Marshal.FreeBSTR((nint)value.Value);
        return text;
    }
}
