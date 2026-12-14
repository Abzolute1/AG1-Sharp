using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Working;

/// <summary>The working memory of one compile: its ceiling and low-water mark, and the rule that set them (context pass 2B).</summary>
/// <param name="Mode">The mode in force; <see cref="WorkingMode.None"/> for the profile's own budget, which embedders that set no mode keep.</param>
/// <param name="Ceiling">The ceiling, the working target <c>T</c>.</param>
/// <param name="LowWater">The low-water mark <c>L</c> a rewrite brings the view down to.</param>
/// <param name="Reason">The rule that set them.</param>
/// <param name="Inputs">What Auto decided from, when it decided at this compile.</param>
internal sealed record WorkingChoice(WorkingMode Mode, int Ceiling, int LowWater, WorkingReason Reason, WorkingInputs? Inputs = null)
{
    /// <summary>The choice as <c>context.compiled</c> records it; null for the profile's own budget.</summary>
    public WorkingReport? Report => Mode == WorkingMode.None ? null : new WorkingReport(Mode, Ceiling, LowWater, Reason, Inputs);
}
