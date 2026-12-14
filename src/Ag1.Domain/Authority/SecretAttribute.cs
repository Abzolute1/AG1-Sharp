namespace Ag1.Domain.Authority;

/// <summary>
/// Marks a type that holds secret material. Such a type must never be serialised, logged or formatted (AG1005).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class SecretAttribute : Attribute;
