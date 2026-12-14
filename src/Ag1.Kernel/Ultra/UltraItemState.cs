namespace Ag1.Kernel.Ultra;

/// <summary>Where a work item of an Ultra turn stands.</summary>
internal enum UltraItemState
{
    /// <summary>Its builder runs, or has not been checked yet.</summary>
    Planned,

    /// <summary>A fresh checker passed it, and its checks passed.</summary>
    Verified,

    /// <summary>It failed its check as many times as it may be built.</summary>
    Failed,

    /// <summary>Its builder ended without a result.</summary>
    NotBuilt,

    /// <summary>It was built, and could not be verified: no verdict, no test ran, or the spend limit or a stop came first.</summary>
    Unverified,
}
