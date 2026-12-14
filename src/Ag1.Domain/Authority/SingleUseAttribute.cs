namespace Ag1.Domain.Authority;

/// <summary>
/// Marks a type whose instances carry authority that may be exercised once. Analyzers AG1001-AG1004 keep such
/// values from being copied, stored or reused (design spec §6.4). Struct is a permitted target only so that
/// AG1001 can report it.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class SingleUseAttribute : Attribute;
