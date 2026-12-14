namespace Ag1.Host.Mcp.Catalog;

/// <summary>One program the Host started for the owner.</summary>
internal interface IUserProgram : IAsyncDisposable
{
    /// <summary>Its standard input.</summary>
    Stream Input { get; }

    /// <summary>Its standard output.</summary>
    Stream Output { get; }

    /// <summary>Its standard error.</summary>
    Stream Errors { get; }

    /// <summary>Completes with its exit code when it ended, or was ended at its limit (then with -1).</summary>
    Task<int> Exited { get; }
}
