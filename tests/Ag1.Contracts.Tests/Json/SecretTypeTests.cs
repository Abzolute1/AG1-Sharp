using System.Reflection;
using System.Text.Json.Serialization;
using Ag1.Contracts.Json;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Testing.Secrets;

namespace Ag1.Contracts.Tests.Json;

/// <summary>
/// No secret is ever serialised (design spec P5.3, "no Debug/Serialize on credential types"; plan revision 61, C2): no
/// source-generated JSON context of the contracts declares a <c>[Secret]</c> type, nor a type with a <c>[Secret]</c>
/// member or a member of a <c>[Secret]</c> type, at any depth; every <c>[Secret]</c> type shows only a constant as
/// text. The in-memory vault tells the redactor of every value it stores and refuses one too short to be redacted.
/// </summary>
public sealed class SecretTypeTests
{
    private static readonly Assembly[] Scanned = [typeof(SecretValue).Assembly, typeof(IpcJsonContext).Assembly];

    [Fact]
    public void No_json_context_declares_or_reaches_a_secret()
    {
        Type[] contexts = [typeof(IpcJsonContext), typeof(ToolsJsonContext), typeof(ModelJsonContext), typeof(JournalJsonContext)];
        var reached = new HashSet<Type>();
        foreach (Type context in contexts)
        {
            foreach (Type declared in context.GetCustomAttributesData()
                .Where(static attribute => attribute.AttributeType == typeof(JsonSerializableAttribute))
                .Select(static attribute => (Type)attribute.ConstructorArguments[0].Value!))
            {
                Reach(declared, reached);
            }
        }

        Assert.NotEmpty(reached);
        Assert.DoesNotContain(reached, IsSecret);
        Assert.DoesNotContain(reached, static type => type.GetProperties().Any(static property => property.IsDefined(typeof(SecretAttribute))));
    }

    [Fact]
    public void Every_secret_type_shows_only_a_constant_and_has_no_string_member()
    {
        Type[] secrets = [.. Scanned.SelectMany(static assembly => assembly.GetTypes()).Where(IsSecret)];

        Assert.Contains(typeof(SecretValue), secrets);
        Assert.All(secrets, static type => Assert.DoesNotContain(type.GetProperties(BindingFlags.Public | BindingFlags.Instance), static property => property.PropertyType == typeof(string)));
        using var secret = new SecretValue("x");
        Assert.Equal(SecretValue.Shown, secret.ToString());
    }

    [Fact]
    public async Task The_in_memory_vault_tells_the_redactor_of_each_value_and_refuses_one_too_short()
    {
        var redactor = new Redactor();
        var vault = new InMemoryVault(redactor);
        vault.Set("anthropic.key", "canary-0123456789");

        using SecretValue? found = await vault.TryGetAsync("anthropic.key", TestContext.Current.CancellationToken);
        SecretValue? missing = await ((ISecretVault)vault).TryGetAsync("other.key", TestContext.Current.CancellationToken);

        Assert.Equal("canary-0123456789", found!.Use(static span => new string(span)));
        Assert.Null(missing);
        Assert.Equal(2, vault.Asked);
        Assert.Equal("the key [redacted]", redactor.Redact("the key canary-0123456789"));
        Assert.Throws<ArgumentException>(() => vault.Set("short.key", "1234567"));
        Assert.Equal("1234567", redactor.Redact("1234567"));
    }

    private static bool IsSecret(Type type) => type.IsDefined(typeof(SecretAttribute), inherit: false);

    /// <summary>Every type reachable from <paramref name="type"/> through public properties, element and generic arguments.</summary>
    private static void Reach(Type type, HashSet<Type> reached)
    {
        if (!reached.Add(type) || type.IsPrimitive || type == typeof(string))
        {
            return;
        }

        if (type.IsArray)
        {
            Reach(type.GetElementType()!, reached);
        }

        foreach (Type argument in type.IsGenericType ? type.GetGenericArguments() : [])
        {
            Reach(argument, reached);
        }

        if (!Scanned.Contains(type.Assembly))
        {
            return;
        }

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Reach(property.PropertyType, reached);
        }

        foreach (JsonDerivedTypeAttribute derived in type.GetCustomAttributes<JsonDerivedTypeAttribute>())
        {
            Reach(derived.DerivedType, reached);
        }
    }
}
