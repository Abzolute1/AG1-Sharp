using System.Reflection;
using System.Xml.Linq;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Architecture;

/// <summary>
/// AC-6.09 (P6.4 contract 1; plan revision 70, C2): no view model, and nothing of the desktop, references the Kernel,
/// the journal, the providers, the Windows security layer, the Host or the tools. It reaches the Host only over its pipe.
/// </summary>
public sealed class DesktopLayeringTests
{
    private static readonly string[] Forbidden = ["Ag1.Kernel", "Ag1.Journal", "Ag1.Providers", "Ag1.Security.Windows", "Ag1.Host", "Ag1.Tools", "Ag1.ToolHost", "Ag1.Cli"];

    [Fact]
    public void The_presentation_assembly_references_only_the_contracts_the_domain_and_the_toolkit()
    {
        string[] references = [.. typeof(ShellViewModel).Assembly.GetReferencedAssemblies().Select(static name => name.Name!).Where(static name => name.StartsWith("Ag1.", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

        Assert.Equal(["Ag1.Contracts", "Ag1.Domain"], references);
    }

    [Theory]
    [InlineData("Ag1.Desktop.Presentation")]
    [InlineData("Ag1.Desktop")]
    public void Neither_desktop_project_names_a_forbidden_project(string project)
    {
        XDocument file = XDocument.Load(RepositoryPaths.Source(project, project + ".csproj"));
        string[] referenced = [.. file.Descendants("ProjectReference").Select(static reference => Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!))];

        Assert.NotEmpty(referenced);
        Assert.DoesNotContain(referenced, reference => Forbidden.Contains(reference, StringComparer.Ordinal));
    }

    [Fact]
    public void The_view_models_namespace_holds_no_type_of_a_forbidden_assembly_in_its_signatures()
    {
        Assembly presentation = typeof(ShellViewModel).Assembly;
        string[] leaks =
        [
            .. presentation.GetTypes()
                .SelectMany(static type => type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .SelectMany(static member => member switch
                {
                    PropertyInfo property => [property.PropertyType],
                    FieldInfo field => [field.FieldType],
                    MethodInfo method => [method.ReturnType, .. method.GetParameters().Select(static parameter => parameter.ParameterType)],
                    _ => Type.EmptyTypes,
                })
                .Select(static type => type.Assembly.GetName().Name!)
                .Where(static name => Forbidden.Contains(name, StringComparer.Ordinal))
                .Distinct(StringComparer.Ordinal),
        ];

        Assert.Empty(leaks);
    }
}
