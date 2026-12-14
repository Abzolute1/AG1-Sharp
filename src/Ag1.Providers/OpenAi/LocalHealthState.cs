namespace Ag1.Providers.OpenAi;

/// <summary>What a local server's <c>GET /health</c> said (plan revision 63, design notes C5).</summary>
public enum LocalHealthState
{
    /// <summary>200: the server is ready.</summary>
    Ready,

    /// <summary>503: the server is loading its model.</summary>
    Loading,

    /// <summary>404, 405 or 501: the server has no such endpoint, which is tolerated.</summary>
    Absent,

    /// <summary>Any other status.</summary>
    Failing,

    /// <summary>No connection, no transfer, or no answer in time.</summary>
    Unreachable,
}
