namespace Ag1.Contracts.Ipc;

/// <summary>The body of a <c>hello_ack</c>: the version the host chose and a nonce that names the connection.</summary>
/// <param name="Version">The protocol version both sides will use.</param>
/// <param name="SessionNonce">32 random bytes, base64.</param>
public sealed record HelloAck(int Version, string SessionNonce);
