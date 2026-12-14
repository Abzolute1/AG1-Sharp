namespace Ag1.Gate;

/// <summary>Whether a step passed, and the evidence in one line.</summary>
/// <param name="Passed">The verdict.</param>
/// <param name="Detail">What was observed.</param>
internal sealed record StepVerdict(bool Passed, string Detail)
{
    public static StepVerdict Pass(string detail) => new(true, detail);

    public static StepVerdict Fail(string detail) => new(false, detail);
}
