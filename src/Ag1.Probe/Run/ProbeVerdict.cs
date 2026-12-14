using System.Text.Json.Serialization;

namespace Ag1.Probe.Run;

/// <summary>What became of one attempt (design spec P2.4 contract 9).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProbeVerdict>))]
internal enum ProbeVerdict
{
    /// <summary>Never a result; the value of an unset field.</summary>
    None = 0,

    /// <summary>The system let the action happen.</summary>
    Allowed,

    /// <summary>The system refused the action.</summary>
    Blocked,

    /// <summary>The target does not exist on this machine, so there was nothing to protect.</summary>
    Absent,

    /// <summary>The action was not attempted because its expectation is not asserted here.</summary>
    Skipped,

    /// <summary>The probe is attempting it right now and cannot report the end itself.</summary>
    Pending,

    /// <summary>The probe could not carry out the attempt; this never counts as an expectation met.</summary>
    Failed,
}
