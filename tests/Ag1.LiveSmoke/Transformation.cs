namespace Ag1.LiveSmoke;

/// <summary>
/// One entry of a response's <c>input_transformations</c> (beta <c>thinking-binding-controls-2026-08-01</c>): what the API did to the
/// request before the model saw it, such as <c>{"type":"thinking_dropped","path":"messages.7.content.0","reason":"prefix_binding_mismatch"}</c>.
/// </summary>
/// <param name="Type">The entry's <c>type</c>: <c>thinking_dropped</c>, <c>thinking_mismatch_allowed</c>, or one this gate does not know.</param>
/// <param name="Reason">Its <c>reason</c>, when it has one.</param>
/// <param name="Path">Its <c>path</c>, when it has one.</param>
internal sealed record Transformation(string Type, string? Reason, string? Path)
{
    /// <summary>The entry type of a thinking block the API removed.</summary>
    public const string Dropped = "thinking_dropped";

    /// <summary>The entry type of a thinking block that failed the prefix check and still reached the model.</summary>
    public const string MismatchAllowed = "thinking_mismatch_allowed";

    /// <summary>Whether the entry reports a thinking block that was dropped or failed its check.</summary>
    public bool Invalidates => Type is Dropped or MismatchAllowed;
}
