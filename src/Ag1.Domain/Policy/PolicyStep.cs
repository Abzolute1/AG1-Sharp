namespace Ag1.Domain.Policy;

/// <summary>One step of a <see cref="PolicyChange"/> and the policy it leads to.</summary>
/// <param name="Kind">What it does.</param>
/// <param name="After">The policy after it.</param>
/// <param name="Rule">The rule of a rule step.</param>
/// <param name="Entry">The entry of an egress step.</param>
public sealed record PolicyStep(PolicyStepKind Kind, PolicyDocument After, PolicyRule? Rule, EgressAllowEntry? Entry);
