using System.Reflection;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Design spec SI-03, AC-3.04: no policy decision can depend on a command line or on any other free text,
/// because nothing of the kind can reach the decision function. This walks the types of everything
/// <see cref="PolicyEngine.Decide"/> is given and allows text in exactly four places: a tool's name, a rule's
/// tool name, and the name and value of a rule's predicate; plus the map of arguments a tool opens to rules.
/// </summary>
public sealed class NoLexicalAllowTests
{
    private static readonly string[] TextAllowed =
    [
        "ActionFacts.Tool",
        "PolicyRule.Tool",
        "ArgumentPredicate.Argument",
        "ArgumentPredicate.Value",
    ];

    private static readonly string[] Forbidden = ["command", "content", "text", "json", "argumentsjson", "path", "url", "script"];

    [Fact]
    public void The_decision_function_takes_a_policy_state_and_an_actions_facts_and_nothing_else()
    {
        MethodInfo decide = typeof(PolicyEngine).GetMethod(nameof(PolicyEngine.Decide))!;

        Assert.Equal([typeof(PolicyState), typeof(ActionFacts)], decide.GetParameters().Select(static parameter => parameter.ParameterType));
        Assert.Equal(typeof(PolicyDecision), decide.ReturnType);
        Assert.Single(typeof(PolicyEngine).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly));
    }

    [Fact]
    public void Nothing_the_decision_reads_can_hold_a_command_line_or_content()
    {
        var seen = new HashSet<Type>();
        var text = new List<string>();
        var maps = new List<string>();
        Walk(typeof(PolicyState), seen, text, maps);
        Walk(typeof(ActionFacts), seen, text, maps);

        Assert.Equal(TextAllowed.Order(StringComparer.Ordinal), text.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["ActionFacts.RuleArguments"], maps, StringComparer.Ordinal);
        Assert.All(seen.SelectMany(static type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)), static property =>
            Assert.DoesNotContain(property.Name, Forbidden, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Records every text-typed and map-typed property reachable from <paramref name="type"/>; fails on any other kind of value.</summary>
    private static void Walk(Type type, HashSet<Type> seen, List<string> text, List<string> maps)
    {
        if (!seen.Add(type))
        {
            return;
        }

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Type value = property.PropertyType;
            string name = $"{type.Name}.{property.Name}";
            if (value == typeof(string))
            {
                text.Add(name);
            }
            else if (value == typeof(IReadOnlyDictionary<string, string>))
            {
                maps.Add(name);
            }
            else if (value.IsGenericType && value.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
            {
                Walk(value.GetGenericArguments()[0], seen, text, maps);
            }
            else if ((string.Equals(value.Namespace, typeof(PolicyState).Namespace, StringComparison.Ordinal) && value.IsClass) || value == typeof(Ag1.Domain.GitHub.GitHubFacts))
            {
                // The GitHub table's facts (2026-12-03) live beside the table, and are held to the same rule as the policy's own.
                Walk(value, seen, text, maps);
            }
            else
            {
                Assert.True(value.IsEnum || value == typeof(bool) || value == typeof(Type), $"{name} is a {value.Name}: a decision may read only flags, enumerations and the allowed names.");
            }
        }
    }
}
