using System.Xml.Linq;
using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// The app's icon is wired and shipped: the desktop's executable carries it (the Start-menu shortcut, the jump list and the Windows
/// apps list show the executable's), its build copies the file beside it for the window's title bar, taskbar and Alt+Tab icon, the
/// file holds every size from 16 to 256 px, and a payload without it is not made. <c>build/Install-Local.ps1</c>'s payload comes
/// from <see cref="PackageCommand"/>, which may only empty a folder inside <c>artifacts</c>.
/// </summary>
public sealed class AppIconTests : IDisposable
{
    private const string Icon = @"Assets\AppIcon.ico";
    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-icon-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void The_desktop_executable_carries_the_icon_and_its_build_copies_the_file_beside_it()
    {
        XDocument project = XDocument.Load(Path.Combine(RepositoryRoot.Path, "src", "Ag1.Desktop", "Ag1.Desktop.csproj"));

        Assert.Equal(Icon, project.Descendants("ApplicationIcon").Single().Value);
        XElement content = Assert.Single(project.Descendants("Content"), static item => string.Equals((string?)item.Attribute("Include"), Icon, StringComparison.Ordinal));
        Assert.Equal("PreserveNewest", (string?)content.Attribute("CopyToOutputDirectory"));
    }

    [Theory]
    [InlineData("Ag1.Cli")]
    [InlineData("Ag1.Host")]
    public void The_client_and_the_host_carry_the_same_icon(string name)
    {
        XDocument project = XDocument.Load(Path.Combine(RepositoryRoot.Path, "src", name, name + ".csproj"));

        string icon = project.Descendants("ApplicationIcon").Single().Value;
        Assert.Equal(Path.GetFullPath(Path.Combine(RepositoryRoot.Path, "src", "Ag1.Desktop", Icon)), Path.GetFullPath(Path.Combine(RepositoryRoot.Path, "src", name, icon)));
    }

    [Fact]
    public void The_icon_file_holds_every_size_from_16_to_256_pixels()
    {
        byte[] icon = File.ReadAllBytes(Path.Combine(RepositoryRoot.Path, "src", "Ag1.Desktop", Icon));

        // ICONDIR: reserved 0, type 1, then the count; each 16-byte entry starts with its width and height, 0 meaning 256.
        Assert.Equal((0, 1), (BitConverter.ToUInt16(icon, 0), BitConverter.ToUInt16(icon, 2)));
        int count = BitConverter.ToUInt16(icon, 4);
        int[] sizes = [.. Enumerable.Range(0, count).Select(entry => icon[6 + (16 * entry)] == 0 ? 256 : icon[6 + (16 * entry)])];
        Assert.All(Enumerable.Range(0, count), entry => Assert.Equal(icon[6 + (16 * entry)], icon[7 + (16 * entry)]));
        // The small icon at 100 to 250 % scaling (16, 20, 24, 32, 40) and the large one up to 256.
        Assert.Subset(sizes.ToHashSet(), new HashSet<int> { 16, 20, 24, 32, 40, 48, 64, 256 });
    }

    [Fact]
    public void A_payload_without_the_icon_is_missing_it()
    {
        string payload = Path.Combine(_root, "payload");
        foreach (string relative in ReleasePackage.RequiredFiles.Where(static file => !file.EndsWith(".ico", StringComparison.Ordinal)))
        {
            string file = Path.Combine(payload, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, relative);
        }

        Assert.Equal(["Assets/AppIcon.ico"], ReleasePackage.Missing(payload));
        Directory.CreateDirectory(Path.Combine(payload, "Assets"));
        File.WriteAllText(Path.Combine(payload, "Assets", "AppIcon.ico"), "icon");
        Assert.Empty(ReleasePackage.Missing(payload));
    }

    [Theory]
    [InlineData("artifacts/install/payload", true)]
    [InlineData(@"artifacts\elsewhere", true)]
    [InlineData("artifacts", false)]
    [InlineData("src", false)]
    [InlineData("artifacts/../src", false)]
    [InlineData(@"C:\Users", false)]
    public void The_package_may_only_replace_a_folder_inside_artifacts(string output, bool allowed)
    {
        Assert.Equal(allowed, PackageCommand.Resolve(RepositoryRoot.Path, output) is not null);
    }
}
