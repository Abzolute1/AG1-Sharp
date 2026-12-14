using Microsoft.UI.Xaml.Automation.Peers;

namespace Ag1.Desktop.Menus;

/// <summary>What UI Automation is told of a <see cref="MenuRow"/>: a menu item, invoked as a button is.</summary>
internal sealed class MenuRowPeer : ButtonAutomationPeer
{
    public MenuRowPeer(MenuRow owner)
        : base(owner)
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.MenuItem;

    protected override string GetClassNameCore() => nameof(MenuRow);
}
