using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Ag1.Gate;

/// <summary>
/// Reads the metadata of a compiled assembly, without loading it, for what it refers to in other assemblies
/// and for the methods it marks with an attribute. A reference that is not in the metadata cannot be called,
/// so the absence of one is a fact about the binary and not about its source.
/// </summary>
internal static class ReferenceScan
{
    /// <summary>Every member of another assembly the assembly at <paramref name="path"/> refers to, as <c>Namespace.Type::Member</c>.</summary>
    public static IReadOnlyList<string> Members(string path) => Read(path, static reader =>
        reader.MemberReferences
            .Select(reader.GetMemberReference)
            .Where(static member => member.Parent.Kind == HandleKind.TypeReference)
            .Select(member => $"{TypeName(reader, (TypeReferenceHandle)member.Parent)}::{reader.GetString(member.Name)}"));

    /// <summary>Every type of another assembly the assembly at <paramref name="path"/> refers to, as <c>Namespace.Type</c>.</summary>
    public static IReadOnlyList<string> Types(string path) => Read(path, static reader => reader.TypeReferences.Select(handle => TypeName(reader, handle)));

    /// <summary>The methods the assembly at <paramref name="path"/> defines and marks with the attribute type named <paramref name="attribute"/>.</summary>
    public static IReadOnlyList<string> Marked(string path, string attribute) => Read(path, reader =>
        reader.MethodDefinitions
            .Where(handle => reader.GetMethodDefinition(handle).GetCustomAttributes().Any(marked => string.Equals(AttributeName(reader, reader.GetCustomAttribute(marked)), attribute, StringComparison.Ordinal)))
            .Select(handle =>
            {
                MethodDefinition method = reader.GetMethodDefinition(handle);
                TypeDefinition type = reader.GetTypeDefinition(method.GetDeclaringType());
                return $"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}::{reader.GetString(method.Name)}";
            }));

    private static string[] Read(string path, Func<MetadataReader, IEnumerable<string>> select)
    {
        using FileStream file = File.OpenRead(path);
        using var image = new PEReader(file);
        return [.. select(image.GetMetadataReader()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static string TypeName(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference type = reader.GetTypeReference(handle);
        return $"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}";
    }

    private static string? AttributeName(MetadataReader reader, CustomAttribute attribute) => attribute.Constructor.Kind switch
    {
        HandleKind.MemberReference when reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
            => reader.GetString(reader.GetTypeReference((TypeReferenceHandle)parent).Name),
        HandleKind.MethodDefinition => reader.GetString(reader.GetTypeDefinition(reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()).Name),
        _ => null,
    };
}
