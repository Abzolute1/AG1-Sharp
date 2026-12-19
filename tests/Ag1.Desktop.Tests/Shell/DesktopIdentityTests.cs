using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Tests.Shell;

public sealed class DesktopIdentityTests
{
    [Fact]
    public void The_installed_profile_retains_its_shell_identity_even_when_named_explicitly()
    {
        var normal = new DesktopIdentity(@"C:\Account\Local\AG1Sharp", @"C:\Account\Local");
        var explicitPath = new DesktopIdentity(@"c:\account\local\other\..\Ag1Sharp\", @"C:\Account\Local");
        Assert.True(normal.IsDefault);
        Assert.True(explicitPath.IsDefault);
        Assert.Equal("AG1Sharp.Desktop", normal.AppId);
        Assert.Equal(normal.AppId, explicitPath.AppId);
        Assert.Equal(normal.InstanceKey, explicitPath.InstanceKey);
    }

    [Fact]
    public void Each_custom_profile_keeps_its_own_windows_and_cannot_register_the_installed_apps_links()
    {
        var one = new DesktopIdentity(@"C:\Local\AG1Sharp-Preview", @"C:\Local");
        var two = new DesktopIdentity(@"C:\Local\AG1Sharp\Other", @"C:\Local");
        Assert.False(one.IsDefault);
        Assert.False(two.IsDefault);
        Assert.NotEqual(DesktopIdentity.Installed, one.AppId, StringComparer.Ordinal);
        Assert.NotEqual(one.AppId, two.AppId, StringComparer.Ordinal);
        Assert.NotEqual(one.InstanceKey, two.InstanceKey, StringComparer.Ordinal);
        Assert.DoesNotContain("Preview", one.AppId, StringComparison.Ordinal);
        Assert.DoesNotContain("Preview", one.InstanceKey, StringComparison.Ordinal);
    }
}
