using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// Brings an element of the Settings column into the window (2026-12-11): Models holds the model menu, the choice of a model, its levels,
/// Ultra and the plan offer above the providers since b5547f3a folded Defaults into it, so what a rig looks for may lie below the fold.
/// </summary>
internal static class SettingsScroll
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ScrollStep = TimeSpan.FromSeconds(1);

    // Folder grants and toolchain discovery run independently. The page can still be showing
    // a progress ring below the grants. The ready list can also be below the fold.
    public static async Task WaitForToolchainsAsync(DesktopApp app, CancellationToken cancellationToken)
    {
        IUIAutomation automation = app.Uia.Automation;
        IUIAutomationCondition ready = automation.CreateOrCondition(
            automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "toolchains.list"),
            automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, "toolchains.empty"));
        await app.Uia.UntilAsync(() => app.Window.FindFirst(TreeScope.TreeScope_Descendants, ready),
            TimeSpan.FromSeconds(60), "the toolchain list or its empty state", cancellationToken);
    }

    /// <summary>
    /// Scrolls the column from its top down, a tenth at a time, until the element <paramref name="automationId"/> is visible, and returns
    /// it; one step further when <paramref name="whole"/>, so that the row under its top edge is drawn too.
    /// </summary>
    public static Task<Element> RevealAsync(DesktopApp app, string automationId, CancellationToken cancellationToken, bool whole = false) =>
        RevealAsync(app, element => string.Equals(element.AutomationId, automationId, StringComparison.Ordinal), automationId, cancellationToken, whole);

    /// <summary>Navigate by the real left list, including the last pages below the fold on a small screen.</summary>
    public static Task<Element> PageAsync(DesktopApp app, string id, CancellationToken cancellationToken) =>
        RevealAsync(app, element => string.Equals(element.AutomationId, id, StringComparison.Ordinal), id, cancellationToken, navigation: true);

    /// <summary>
    /// Scrolls the column from its top down, pass after pass, until a visible element meets <paramref name="match"/>, and returns it;
    /// one step further when <paramref name="whole"/>. Throws when nothing meets it within 30 s.
    /// </summary>
    public static async Task<Element> RevealAsync(DesktopApp app, Func<Element, bool> match, string what, CancellationToken cancellationToken, bool whole = false, bool navigation = false) =>
        await WithinAsync(app, navigation ? "settings.navigation" : "settings.scroll", match, what, cancellationToken, whole);

    /// <summary>Use the same visible, scrollable UI as the owner even when the control starts below the fold.</summary>
    public static async Task<Element> WithinAsync(DesktopApp app, string column, Func<Element, bool> match, string what, CancellationToken cancellationToken, bool whole = false)
    {
        if (!whole && Element.Visible(app.Uia, app.Window).FirstOrDefault(match) is { } present)
        {
            return present;
        }

        long start = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(start) < Patience)
        {
            var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync(column, cancellationToken)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
            Element? found = null;
            for (int percent = 0; percent <= 100; percent += 10)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TimeSpan left = Patience - TimeProvider.System.GetElapsedTime(start);
                if (left <= TimeSpan.Zero)
                {
                    break;
                }

                if (scroll.CurrentVerticallyScrollable != 0)
                {
                    scroll.SetScrollPercent(-1, percent);
                    // Focus and row expansion can supersede a scroll request. Give each position a bounded
                    // event wait, then inspect the actual visible tree even if the column settled elsewhere.
                    _ = await app.Uia.TryUntilAsync(
                        () => scroll.CurrentVerticallyScrollable == 0 || Math.Abs(scroll.CurrentVerticalScrollPercent - percent) < 1
                            || (!whole && Element.Visible(app.Uia, app.Window).Any(match))
                            ? app.Window
                            : null,
                        left < ScrollStep ? left : ScrollStep,
                        cancellationToken);
                }

                Element? current = Element.Visible(app.Uia, app.Window).FirstOrDefault(match);
                if (found is not null)
                {
                    // A narrow row may leave the viewport after that last step. Restore it before invoking.
                    if (current is not null)
                    {
                        return current;
                    }

                    scroll.SetScrollPercent(-1, Math.Max(0, percent - 10));
                    return (await app.UntilAsync(visible => visible.Any(match), what, cancellationToken)).First(match);
                }

                found = current;
                if (found is not null && (!whole || scroll.CurrentVerticallyScrollable == 0))
                {
                    return found;
                }
            }

            if (found is not null)
            {
                return found;
            }
        }

        throw new TimeoutException($"No scroll of {column} brought {what} into view within 30 s.");
    }
}
