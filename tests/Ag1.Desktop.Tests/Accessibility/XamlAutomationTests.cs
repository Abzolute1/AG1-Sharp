using System.Xml.Linq;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Accessibility;

/// <summary>
/// AC-6.03's static half (P6.4 contract 8; plan revision 70, C7): every interactive element in the desktop's XAML sets
/// both <c>AutomationProperties.AutomationId</c> and <c>AutomationProperties.Name</c>, and no id is used twice. The UI
/// tests check the live tree, rows that a list makes from data among them.
/// </summary>
public sealed class XamlAutomationTests
{
    private static readonly string[] Interactive =
    [
        "Button", "HyperlinkButton", "ToggleButton", "RepeatButton", "DropDownButton", "SplitButton", "CheckBox", "RadioButton",
        "RadioButtons", "ComboBox", "ListView", "GridView", "ListBox", "TextBox", "PasswordBox", "AutoSuggestBox", "Slider",
        "ToggleSwitch", "TabView", "NavigationView", "MenuFlyoutItem", "AppBarButton", "NumberBox", "Expander",
    ];

    [Fact]
    public void Every_interactive_element_has_an_automation_id_and_a_name_and_no_id_repeats()
    {
        var missing = new List<string>();
        var ids = new List<string>();
        var templated = new List<(string Id, bool InTemplate)>();
        foreach (string file in Directory.GetFiles(RepositoryPaths.Source("Ag1.Desktop"), "*.xaml", SearchOption.AllDirectories).Where(static path => !path.Contains("\\obj\\", StringComparison.Ordinal) && !path.Contains("\\bin\\", StringComparison.Ordinal)))
        {
            foreach (XElement element in XDocument.Load(file).Descendants().Where(static element => Interactive.Contains(element.Name.LocalName, StringComparer.Ordinal)))
            {
                string? id = Automation(element, "AutomationId");
                string? name = Automation(element, "Name");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                {
                    missing.Add($"{Path.GetFileName(file)}: {element.Name.LocalName} {(string?)element.Attribute("Content") ?? (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))}");
                }
                else
                {
                    ids.Add(id);
                    if (id.StartsWith("{x:Bind ", StringComparison.Ordinal))
                    {
                        // A control a template repeats takes its id from its item; the UI tests check each one live.
                        templated.Add((id, element.Ancestors().Any(static ancestor => string.Equals(ancestor.Name.LocalName, "DataTemplate", StringComparison.Ordinal))));
                    }
                }
            }
        }

        Assert.Empty(missing);
        Assert.NotEmpty(ids);
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(templated, static found => Assert.True(found.InTemplate, $"{found.Id} is bound outside a data template"));
        Assert.All(ids.Where(static id => !id.StartsWith("{x:Bind ", StringComparison.Ordinal)), static id => Assert.Matches("^[a-z]+(\\.[a-z0-9]+(-[a-z0-9]+)*)+$", id));
    }

    private static string? Automation(XElement element, string property) =>
        (string?)element.Attributes().FirstOrDefault(attribute => string.Equals(attribute.Name.LocalName, "AutomationProperties." + property, StringComparison.Ordinal));
}
