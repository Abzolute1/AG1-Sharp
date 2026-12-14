using System.Xml.Linq;
using Ag1.Testing;

namespace Ag1.Journal.Tests.Architecture;

/// <summary>
/// The dependency rules of design spec §5.3, read from the project files: which assembly may reference which.
/// A rule that is broken here cannot be compiled away later.
/// </summary>
public sealed class LayeringTests
{
    [Fact]
    public void The_tools_library_references_only_the_domain_and_the_contracts_and_no_package()
    {
        XDocument project = Project("Ag1.Tools");

        Assert.Equal(["Ag1.Domain", "Ag1.Contracts"], References(project), StringComparer.Ordinal);
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_kernel_references_only_the_domain_and_the_contracts_and_no_package()
    {
        XDocument project = Project("Ag1.Kernel");

        Assert.Equal(["Ag1.Domain", "Ag1.Contracts"], References(project), StringComparer.Ordinal);
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_providers_reference_only_the_domain_and_the_contracts_and_no_package()
    {
        // §5.3; plan revision 61, C5: the bytes go through the egress port, never through a network library of their own.
        XDocument project = Project("Ag1.Providers");

        Assert.Equal(["Ag1.Domain", "Ag1.Contracts"], References(project), StringComparer.Ordinal);
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_mcp_client_references_only_the_domain_and_the_contracts_and_no_package()
    {
        // §5.3; plan revision 104, design notes C3: the wire codec and, later, the trust model; no I/O library of its own.
        XDocument project = Project("Ag1.Mcp");

        Assert.Equal(["Ag1.Domain", "Ag1.Contracts"], References(project), StringComparer.Ordinal);
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_command_line_client_references_only_the_contracts()
    {
        XDocument project = Project("Ag1.Cli");

        // It holds no authority: nothing of the kernel, the journal, the containment adapter or a provider (§5.3).
        Assert.Equal(["Ag1.Contracts"], References(project), StringComparer.Ordinal);
    }

    [Fact]
    public void The_host_is_the_composition_root_of_every_library()
    {
        Assert.Equal(
            ["Ag1.Domain", "Ag1.Contracts", "Ag1.Journal", "Ag1.Kernel", "Ag1.Providers", "Ag1.Tools", "Ag1.Security.Windows", "Ag1.Mcp"],
            References(Project("Ag1.Host")),
            StringComparer.Ordinal);
    }

    [Fact]
    public void The_tool_host_references_the_tools_and_the_containment_adapter_and_nothing_that_holds_authority()
    {
        XDocument project = Project("Ag1.ToolHost");

        Assert.Equal(["Ag1.Tools", "Ag1.Security.Windows"], References(project), StringComparer.Ordinal);
        Assert.Empty(project.Descendants("PackageReference"));
    }

    private static XDocument Project(string name) => XDocument.Load(RepositoryPaths.Source(name, name + ".csproj"));

    /// <summary>The names of the projects a project references, in the order it lists them.</summary>
    private static string[] References(XDocument project) =>
        [.. project.Descendants("ProjectReference").Select(static reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')))];
}
