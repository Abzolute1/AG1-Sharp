namespace Ag1.Domain.Authority;

/// <summary>
/// On a method: calling it uses up the single-use receiver. On a parameter: passing a single-use value uses it up.
/// After a consuming use the value must not be read again (AG1003).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Parameter, Inherited = false)]
public sealed class ConsumesAttribute : Attribute;
