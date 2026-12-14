using Ag1.Security.Windows.Ipc;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Ipc;

/// <summary>
/// The desktop's condition for the owner role (plan revision 82, design notes C27): only a window a person
/// can see counts, put to windows of each kind this process makes.
/// </summary>
[Trait("Screen", "Shows")]
public sealed class DesktopWindowCheckTests
{
    [Fact]
    public void Only_a_window_a_person_can_see_counts()
    {
        using (TestWindow plain = TestWindow.Create(TestWindow.Visible))
        {
            Assert.True(DesktopWindowCheck.IsSeen(plain.Handle));
            Assert.True(DesktopWindowCheck.HasSeenWindow(Environment.ProcessId));
            Assert.False(DesktopWindowCheck.HasSeenWindow(4));
        }

        using (TestWindow opaque = TestWindow.Create(TestWindow.Visible, TestWindow.Layered))
        {
            opaque.SetAlpha(255);
            Assert.True(DesktopWindowCheck.IsSeen(opaque.Handle));
        }

        using TestWindow hidden = TestWindow.Create(0);
        using TestWindow disabled = TestWindow.Create(TestWindow.Visible | TestWindow.Disabled);
        using TestWindow clickThrough = TestWindow.Create(TestWindow.Visible, TestWindow.Layered | TestWindow.ClickThrough);
        using TestWindow transparent = TestWindow.Create(TestWindow.Visible, TestWindow.Layered);
        transparent.SetAlpha(0);
        using TestWindow away = TestWindow.Create(TestWindow.Visible, x: -30_000, y: -30_000);
        using TestWindow tiny = TestWindow.Create(TestWindow.Visible, side: DesktopWindowCheck.MinimumSide - 8);
        using TestWindow cloaked = TestWindow.Create(TestWindow.Visible);
        cloaked.Cloak();

        Assert.Equal(
            [false, false, false, false, false, false, false],
            new[] { hidden, disabled, clickThrough, transparent, away, tiny, cloaked }.Select(static window => DesktopWindowCheck.IsSeen(window.Handle)));
        Assert.False(DesktopWindowCheck.HasSeenWindow(Environment.ProcessId));
        Assert.False(DesktopWindowCheck.HasSeenWindow(0));
    }
}
