using Ag1.Contracts.Events;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The words of a goal's review (P4.4 contract 10; plan revision 46, T3): one place for the reasons and a receipt's status, so that
/// the owner's question (<see cref="GoalReviews"/>) and the desktop's view of it (<c>review.read</c>, plan revision 84, C29) say the
/// same. Words only; nothing decides on them.
/// </summary>
public static class ReviewWords
{
    /// <summary>Why a goal needs the owner's review, in words.</summary>
    public static string Explain(ReviewReason reason) => reason switch
    {
        ReviewReason.NoVerifier => "no verifier: nothing checked the work",
        ReviewReason.VerifierConfigDrift => "the verifiers' configuration changed since the goal started",
        ReviewReason.SourceDrift => "the sources changed during or after the checks it cites",
        ReviewReason.VerifierInputsModified => "tests or other files the verifiers rely on were added, changed or removed during the goal (the changed paths list them), so its passing checks may rest on tests the model wrote",
        ReviewReason.ReviewFindings => "the independent review failed three times or more, and the model put its latest findings to you instead of fixing them again",
        ReviewReason.TestStrengthBelowBar => "the strength check failed three times or more: the tests still miss changes of the code, which the model put to you instead of fixing them again",
        _ => CognitionJson.Word(reason),
    };

    /// <summary>A receipt's status in a word, as the question shows it.</summary>
    public static string Status(VerificationStatus status) => CognitionJson.Word(status);
}
