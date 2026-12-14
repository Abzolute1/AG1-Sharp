namespace Ag1.Kernel.Goals;

/// <summary>
/// The turn that would start a large goal offered plan first instead (2026-12-11, <see cref="PlanOffer"/>): it ends normally, without
/// asking the model and without a goal.
/// </summary>
public sealed class PlanOfferMadeException : Exception
{
    /// <summary>The offer was made.</summary>
    public PlanOfferMadeException()
        : base("The harness offered to plan the goal first.")
    {
    }

    /// <summary>The offer was made, as <paramref name="message"/> says.</summary>
    public PlanOfferMadeException(string message)
        : base(message)
    {
    }

    /// <summary>The offer was made, as <paramref name="message"/> says, after <paramref name="innerException"/>.</summary>
    public PlanOfferMadeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
