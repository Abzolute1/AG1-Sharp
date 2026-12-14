namespace Ag1.Contracts.Ipc;

/// <summary>The body of a <c>hello</c>: who is connecting and which protocol versions it speaks.</summary>
/// <param name="Protocol">Always <c>ag1s-ipc</c>.</param>
/// <param name="Versions">The protocol versions the sender supports.</param>
/// <param name="Role">The role the sender asks for on this channel, for example <c>owner</c> or <c>automation</c>.</param>
/// <param name="BuildId">The sender's build identifier.</param>
/// <param name="Nonce">32 random bytes, base64.</param>
public sealed record Hello(string Protocol, IReadOnlyList<int> Versions, string Role, string BuildId, string Nonce);
