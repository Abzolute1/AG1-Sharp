using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ag1.Contracts.Json;

namespace Ag1.Contracts.Tests.Json;

/// <summary>
/// The IPC context leaves a null member out when it writes and requires every constructor parameter without a default when it reads
/// (<see cref="IpcJsonContext"/>). A member that may be null and has no default would be written out and then refused: a message the
/// sender cannot be read back by its receiver. Found on 2026-12-03 in a GitHub installation's count of repositories (fixed); this holds
/// every type the context declares, and every type they hold, to it. The members that already had the fault when it was found are named
/// in <see cref="Before"/>, outside the GitHub work that found them, and reported to the owner: the list may only shrink, and a new one fails.
/// </summary>
public sealed class OmittedMemberTests
{
    /// <summary>The members found with the fault on 2026-12-03, each fixed by a default of null (the parameter moved last) or by writing it when null.</summary>
    private static readonly string[] Before = ["HostSandboxesBody.entries", "HostSandboxesBody.own", "McpCatalogToolBody.description", "ModelSetBody.profile"];

    [Fact]
    public void No_member_that_may_be_null_is_required_to_read()
    {
        List<string> failures = Faults();
        string[] added = [.. failures.Except(Before, StringComparer.Ordinal)];
        Assert.True(added.Length == 0, "Written out when null, then required to read: " + string.Join(", ", added));
    }

    [Fact]
    public void The_members_found_before_are_still_named_only_while_they_have_the_fault()
    {
        List<string> failures = Faults();
        string[] fixedSince = [.. Before.Except(failures, StringComparer.Ordinal)];
        Assert.True(fixedSince.Length == 0, "Fixed, so take them off the list: " + string.Join(", ", fixedSince));
    }

    private static List<string> Faults()
    {
        JsonSerializerContext context = IpcJsonContext.Default;
        var seen = new HashSet<Type>();
        var pending = new Queue<Type>(context.GetType().GetCustomAttributesData()
            .Where(static attribute => attribute.AttributeType == typeof(JsonSerializableAttribute))
            .Select(static attribute => (Type)attribute.ConstructorArguments[0].Value!));
        var failures = new List<string>();
        while (pending.TryDequeue(out Type? type))
        {
            if (!seen.Add(type) || context.GetTypeInfo(type) is not { } info)
            {
                continue;
            }

            if (info.ElementType is { } element)
            {
                pending.Enqueue(element);
            }

            foreach (JsonPropertyInfo property in info.Kind == JsonTypeInfoKind.Object ? info.Properties : [])
            {
                pending.Enqueue(property.PropertyType);
                if (property.IsRequired && property.IsGetNullable)
                {
                    failures.Add($"{type.Name}.{property.Name}");
                }
            }
        }

        return failures;
    }
}
