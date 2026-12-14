using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Testing;

namespace Ag1.Journal.Tests.Architecture;

/// <summary>
/// The domain is pure (design spec §5.1, AC-1.03): no package or project references, only the shared
/// framework, and no reference to files, pipes, sockets, processes, threads or the environment. This is the
/// "banned I/O in the domain" containment probe. The check reads the built assemblies' metadata.
/// </summary>
public sealed class DomainPurityTests
{
    private static readonly string[] BannedTypes =
    [
        "System.IO.File", "System.IO.Directory", "System.IO.FileStream", "System.IO.FileInfo", "System.IO.DirectoryInfo",
        "System.Diagnostics.Process", "System.Threading.Thread", "System.Environment",
    ];

    private static readonly string[] BannedNamespaces = ["System.IO.Pipes", "System.Net"];

    [Fact]
    public void The_domain_project_has_no_package_or_project_references()
    {
        XDocument project = XDocument.Load(RepositoryPaths.Source("Ag1.Domain", "Ag1.Domain.csproj"));

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Empty(project.Descendants("ProjectReference"));
    }

    [Fact]
    public void The_contracts_project_references_only_the_domain()
    {
        XDocument project = XDocument.Load(RepositoryPaths.Source("Ag1.Contracts", "Ag1.Contracts.csproj"));

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Equal(["..\\Ag1.Domain\\Ag1.Domain.csproj"], project.Descendants("ProjectReference").Select(static r => r.Attribute("Include")!.Value), StringComparer.Ordinal);
    }

    [Fact]
    public void The_containment_adapter_references_only_the_domain_and_reaches_the_journal_through_a_port()
    {
        XDocument adapter = XDocument.Load(RepositoryPaths.Source("Ag1.Security.Windows", "Ag1.Security.Windows.csproj"));
        XDocument journal = XDocument.Load(RepositoryPaths.Source("Ag1.Journal", "Ag1.Journal.csproj"));

        Assert.Equal(["..\\Ag1.Domain\\Ag1.Domain.csproj"], adapter.Descendants("ProjectReference").Select(static r => r.Attribute("Include")!.Value), StringComparer.Ordinal);
        Assert.Equal(["Microsoft.Windows.CsWin32"], adapter.Descendants("PackageReference").Select(static r => r.Attribute("Include")!.Value), StringComparer.Ordinal);
        Assert.DoesNotContain(journal.Descendants("ProjectReference"), static r => r.Attribute("Include")!.Value.Contains("Security.Windows", StringComparison.Ordinal));
    }

    [Fact]
    public void The_probe_references_the_adapter_and_never_the_journal()
    {
        XDocument probe = XDocument.Load(RepositoryPaths.Source("Ag1.Probe", "Ag1.Probe.csproj"));

        Assert.Equal(["..\\Ag1.Security.Windows\\Ag1.Security.Windows.csproj"], probe.Descendants("ProjectReference").Select(static r => r.Attribute("Include")!.Value), StringComparer.Ordinal);
    }

    [Fact]
    public void The_domain_assembly_references_only_the_shared_framework()
    {
        string[] references = AssemblyReferences(typeof(Sha256Digest).Assembly);

        Assert.NotEmpty(references);
        Assert.All(references, static name => Assert.Contains(name, SharedFrameworkAssemblies()));
    }

    [Fact]
    public void The_contracts_assembly_references_only_the_domain_and_the_shared_framework()
    {
        string[] references = AssemblyReferences(typeof(EventRegistry).Assembly);

        Assert.Contains("Ag1.Domain", references, StringComparer.Ordinal);
        Assert.All(references.Where(static name => !string.Equals(name, "Ag1.Domain", StringComparison.Ordinal)), static name => Assert.Contains(name, SharedFrameworkAssemblies()));
    }

    [Theory]
    [InlineData(typeof(Sha256Digest))]
    [InlineData(typeof(EventRegistry))]
    public void Pure_assemblies_reference_no_file_pipe_network_process_thread_or_environment_type(Type anchor)
    {
        string[] referencedTypes = TypeReferences(anchor.Assembly);

        Assert.NotEmpty(referencedTypes);
        Assert.DoesNotContain(referencedTypes, static type => BannedTypes.Contains(type, StringComparer.Ordinal));
        Assert.DoesNotContain(referencedTypes, static type => BannedNamespaces.Any(ns => type.StartsWith(ns + ".", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_check_itself_can_see_banned_types()
    {
        // The journal assembly does file I/O, so the same scan must find what the pure assemblies must not have.
        string[] referencedTypes = TypeReferences(typeof(SqliteJournal).Assembly);

        Assert.Contains("System.IO.File", referencedTypes, StringComparer.Ordinal);
        Assert.Contains("System.IO.FileStream", referencedTypes, StringComparer.Ordinal);
        Assert.Contains("System.Environment", referencedTypes, StringComparer.Ordinal);
    }

    private static HashSet<string> SharedFrameworkAssemblies()
    {
        string directory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return [.. Directory.GetFiles(directory, "*.dll").Select(static path => Path.GetFileNameWithoutExtension(path))];
    }

    private static string[] AssemblyReferences(Assembly assembly) => Read(
        assembly,
        static metadata => [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))]);

    private static string[] TypeReferences(Assembly assembly) => Read(
        assembly,
        static metadata => [.. metadata.TypeReferences.Select(handle =>
        {
            TypeReference reference = metadata.GetTypeReference(handle);
            return metadata.GetString(reference.Namespace) + "." + metadata.GetString(reference.Name);
        })]);

    private static string[] Read(Assembly assembly, Func<MetadataReader, string[]> select)
    {
        using FileStream file = File.OpenRead(assembly.Location);
        using var portableExecutable = new PEReader(file);
        return select(portableExecutable.GetMetadataReader());
    }
}
