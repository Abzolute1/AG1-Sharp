using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>model.set</c> (audit 2026-12-02, P1 and P11), owner only: the model and effort of one session, or the default of new
/// sessions. A session's choice takes effect at its next turn; a turn that runs keeps its model. Answered with the
/// <see cref="ModelListBody"/> of the session, or of new sessions.
/// </summary>
/// <param name="Profile">
/// The id of the profile to use; null with a session to let the session follow the default of new sessions, and without one to
/// leave new sessions with no default.
/// </param>
/// <param name="SessionId">The session; null for the default of new sessions.</param>
/// <param name="Effort">
/// With a session only: the effort to ask for, one of <c>low</c>, <c>medium</c>, <c>high</c>, <c>xhigh</c> and <c>max</c>; null for
/// the profile's own, or <c>high</c> when it names none. A profile's own effort is set with <c>model.add</c>.
/// </param>
public sealed record ModelSetBody(string? Profile, SessionId? SessionId = null, string? Effort = null);

/// <summary>
/// <c>model.add</c> (P1), owner only: a provider profile in the owner's store, <c>providers.json</c>, which replaces one of the
/// same id, a built-in one included. Answered with the <see cref="ModelListBody"/> of new sessions.
/// </summary>
/// <param name="Id">The profile's id: 1 to 64 lower-case letters, digits, <c>.</c>, <c>-</c> or <c>_</c>.</param>
/// <param name="Protocol">One of <see cref="ModelProtocols"/>.</param>
/// <param name="BaseUrl">
/// The base URL: <c>https</c> on port 443 for a public endpoint; <c>http</c> or <c>https</c> on any port for a local or private one.
/// </param>
/// <param name="Model">The model's id as the endpoint names it.</param>
/// <param name="ContextWindow">The model's context window in tokens.</param>
/// <param name="MaxOutputTokens">The most tokens one answer may have; below the window.</param>
/// <param name="Network">
/// Where the endpoint is, one of <see cref="ModelNetworks"/>: this machine, the owner's own network, or the public internet.
/// </param>
/// <param name="SecretRef">
/// The name of the key in the vault, as <c>ag1s secret set provider &lt;name&gt;</c> stores it; null for an endpoint without one.
/// Only the name travels, never a key.
/// </param>
/// <param name="Effort">The effort the profile asks for when a session names none; null for <c>high</c>.</param>
/// <param name="MakeDefault">Whether new sessions use it from now on.</param>
public sealed record ModelAddBody(
    string Id,
    string Protocol,
    Uri BaseUrl,
    string Model,
    int ContextWindow,
    int MaxOutputTokens,
    string Network = ModelNetworks.Public,
    string? SecretRef = null,
    string? Effort = null,
    bool MakeDefault = false);

/// <summary><c>model.remove</c> (P1), owner only: removes the owner's profile; a built-in one comes back as it ships.</summary>
/// <param name="Id">The profile's id.</param>
public sealed record ModelRemoveBody(string Id);

/// <summary>The words of where a profile's endpoint is (P1).</summary>
public static class ModelNetworks
{
    /// <summary>The public internet: <c>https</c> on port 443, public addresses only.</summary>
    public const string Public = "public";

    /// <summary>This machine: loopback addresses only.</summary>
    public const string Local = "local";

    /// <summary>The owner's own network, a LAN or a tailnet: private or loopback addresses only.</summary>
    public const string Private = "private";
}
