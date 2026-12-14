using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Ag1.Desktop.Approvals;

/// <summary>What UI Automation reads of a <see cref="DisclosureButton"/>: a button that expands and collapses.</summary>
internal sealed class DisclosureButtonPeer : ButtonAutomationPeer, IExpandCollapseProvider
{
    private readonly DisclosureButton _owner;

    public DisclosureButtonPeer(DisclosureButton owner)
        : base(owner)
    {
        _owner = owner;
    }

    public ExpandCollapseState ExpandCollapseState => _owner.IsExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    public void Collapse() => _owner.IsExpanded = false;

    public void Expand() => _owner.IsExpanded = true;

    /// <summary>Tells UI Automation it opened or closed.</summary>
    public void Changed(bool before, bool after) => RaisePropertyChangedEvent(
        ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
        before ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed,
        after ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);

    protected override object? GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);
}
