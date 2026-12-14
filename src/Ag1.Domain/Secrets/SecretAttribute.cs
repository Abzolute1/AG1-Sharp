namespace Ag1.Domain.Secrets;

/// <summary>
/// Marks a type that carries a secret, or a member that holds one (design spec P5.3, P5.4 contract 3; plan revision 61,
/// design notes C2). No source-generated JSON context may declare such a type or a type
/// with such a member, and such a type shows nothing of its value as text; an architecture test holds both.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class SecretAttribute : Attribute;
