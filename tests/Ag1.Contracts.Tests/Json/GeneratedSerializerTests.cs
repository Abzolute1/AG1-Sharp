using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Json;
using Ag1.Contracts.Tests.Events;

namespace Ag1.Contracts.Tests.Json;

/// <summary>
/// The System.Text.Json source generator can emit a second, "fast path" serialiser per type. That serialiser
/// ignores custom converters: it would write an identifier as <c>{"value":1}</c> instead of its text form. Both
/// contexts therefore generate metadata only, and these tests prove no fast path exists for any type.
/// </summary>
public sealed class GeneratedSerializerTests
{
    public static TheoryData<string> SampleTypes => [.. SamplePayloads.All.Select(static s => s.Type)];

    public static TheoryData<Type> IpcTypes =>
    [
        typeof(Hello), typeof(HelloAck), typeof(EnvelopeWire), typeof(ErrorBody), typeof(ToolExecuteBody), typeof(ToolOutputBody),
        typeof(ToolResultBody), typeof(ToolCancelBody), typeof(WorkspaceRevisionBody), typeof(WorkspaceRevisionResultBody), typeof(ToolHostConfig),
    ];

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void No_fast_path_serialiser_exists_for_a_journal_payload(string type)
    {
        Assert.True(EventRegistry.TryFind(type, out EventDescriptor? descriptor));

        Assert.Null(FastPathOf(JournalJsonContext.Default, descriptor.PayloadType));
    }

    [Theory]
    [MemberData(nameof(IpcTypes))]
    public void No_fast_path_serialiser_exists_for_an_ipc_message(Type type) =>
        Assert.Null(FastPathOf(IpcJsonContext.Default, type));

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void Every_payload_type_is_served_by_the_context_with_camel_case_metadata(string type)
    {
        Assert.True(EventRegistry.TryFind(type, out EventDescriptor? descriptor));

        JsonTypeInfo? info = JournalJsonContext.Default.GetTypeInfo(descriptor.PayloadType);

        Assert.NotNull(info);
        Assert.Equal(descriptor.PayloadType, info.Type);
        Assert.All(info.Properties, static property => Assert.Equal(char.ToLowerInvariant(property.Name[0]), property.Name[0]));
    }

    [Fact]
    public void The_contexts_serve_only_the_types_they_declare_with_strict_options()
    {
        Assert.Null(JournalJsonContext.Default.GetTypeInfo(typeof(Hello)));
        Assert.Null(IpcJsonContext.Default.GetTypeInfo(typeof(OpProposed)));
        Assert.NotNull(IpcJsonContext.Default.GetTypeInfo(typeof(Hello)));
        Assert.Equal(64, IpcJsonContext.Default.Options.MaxDepth);
        Assert.False(JournalJsonContext.Default.Options.AllowDuplicateProperties);
        Assert.False(IpcJsonContext.Default.Options.AllowDuplicateProperties);
        Assert.Equal(JsonUnmappedMemberHandling.Disallow, JournalJsonContext.Default.Options.UnmappedMemberHandling);
        Assert.Equal(JsonUnmappedMemberHandling.Disallow, IpcJsonContext.Default.Options.UnmappedMemberHandling);
        Assert.Equal(55, JournalJsonContext.Default.Options.Converters.Count);
    }

    /// <summary>The generated fast-path serialiser of a type, or null when the generator emitted none.</summary>
    private static object? FastPathOf(JsonSerializerContext context, Type type)
    {
        JsonTypeInfo info = context.GetTypeInfo(type)!;
        return info.GetType().GetProperty("SerializeHandler")!.GetValue(info);
    }
}
