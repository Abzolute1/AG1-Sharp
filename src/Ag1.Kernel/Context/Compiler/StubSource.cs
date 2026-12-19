namespace Ag1.Kernel.Context.Compiler;

/// <summary>What a stub is made from: the original result and where it is kept.</summary>
/// <param name="ArtifactId">The artifact that holds the whole result.</param>
/// <param name="Tool">The tool that produced it.</param>
/// <param name="Text">
/// The result's text as the model was first shown it; null when it is exactly the text inside the result's envelope, which the artifact's
/// digest showed, and then it is read from there when a stub is worded instead of being held twice for the session's life (audit
/// 2026-12-02, V12).
/// </param>
/// <param name="Bytes">The size of the whole result in bytes.</param>
/// <param name="Sha256">The SHA-256 of the whole result, 64 hex digits.</param>
/// <param name="FileReference">For a file read: <c>file:&lt;path&gt;@sha256:&lt;hex&gt;</c> of the file that was read; otherwise null.</param>
/// <param name="LineRange">For a file read: the lines that were read, as <c>first-last</c>; otherwise null.</param>
/// <param name="Page">For a page read back from an artifact: which bytes of <paramref name="ArtifactId"/> it showed; otherwise null.</param>
/// <param name="OutputTruncated">Whether the artifact contains only the beginning of a command's output.</param>
internal sealed record StubSource(string ArtifactId, string Tool, string? Text, long Bytes, string Sha256, string? FileReference = null, string? LineRange = null, PageRange? Page = null, bool OutputTruncated = false);
