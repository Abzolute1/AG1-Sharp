namespace Ag1.LiveSmoke;

/// <summary>One message of a request as the prefix comparison sees it: its role and, per content block, its type and a digest.</summary>
/// <param name="Role">The role.</param>
/// <param name="Blocks">Each block as <c>type:digest</c>, in order.</param>
internal sealed record MessageDigest(string Role, IReadOnlyList<string> Blocks);
