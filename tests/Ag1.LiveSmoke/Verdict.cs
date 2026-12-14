using System.Text.Json.Serialization;

namespace Ag1.LiveSmoke;

/// <summary>How a scenario came out.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Verdict>))]
internal enum Verdict
{
    /// <summary>It did not run: an earlier stop, such as the budget, came first.</summary>
    NotRun = 0,

    /// <summary>Every check held.</summary>
    Pass,

    /// <summary>A check did not hold.</summary>
    Fail,

    /// <summary>No check failed, but what one needed to see was not there; the reasons say what.</summary>
    NotObservable,

    /// <summary>Recorded and not judged: what the model chose to do (scenario j).</summary>
    Observation,
}
