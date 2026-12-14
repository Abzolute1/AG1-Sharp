namespace Ag1.LiveSmoke;

/// <summary>What one run of the gate was asked for.</summary>
/// <param name="Model">The model id asked for; the gate refuses any but <see cref="GateLimits.Model"/>.</param>
/// <param name="Effort">The effort asked for; the gate refuses any but <see cref="GateLimits.Effort"/>.</param>
/// <param name="Budget">The token budget, in weighted tokens.</param>
/// <param name="MaxRequests">The most model requests.</param>
/// <param name="MaxTokens">Every request's <c>max_tokens</c>.</param>
/// <param name="DataDirectory">The Host's data folder: the gate's own, never the user's.</param>
/// <param name="Extended">Whether this is the extended run (<c>--extended</c>): scenarios g to m, with their own caps and the higher run caps.</param>
internal sealed record GateSettings(string Model, string Effort, long Budget, int MaxRequests, int MaxTokens, string DataDirectory, bool Extended = false)
{
    /// <summary>The gate's data folder unless told otherwise: outside AppData, so that a key stored from the owner's own terminal and a run started by automation see the same folder.</summary>
    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AG1 Sharp", "live-smoke", "data");

    /// <summary>Where the runs' transcripts go: beside the data folder.</summary>
    public string RunsDirectory => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DataDirectory).TrimEnd(Path.DirectorySeparatorChar))!, "runs");
}
