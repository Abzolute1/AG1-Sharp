namespace Ag1.Domain.Authority;

/// <summary>
/// Marks the few types that are allowed to hold a single-use value in a field between its issue and its use
/// (AG1002 exempts them).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class TicketCustodianAttribute : Attribute;
