namespace Ag1.Contracts;

/// <summary>
/// Marks a method whose output is for a person to look at: the fields of an approval, a line of progress, a
/// description for comparing two runs. Such output is not authoritative. It never enters a model's context, a
/// digest or a replay, and nothing that loads or replays a recorded conversation may call it
/// (design spec §7.12.5, CV-8).
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class DisplayOnlyAttribute : Attribute;
