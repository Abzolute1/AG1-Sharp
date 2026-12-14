namespace Ag1.Domain.Preview;

/// <summary>
/// A request of the page in the preview that the pane refused (P9.3 rule 6; plan revision 167): nothing was sent. The journal records
/// it as an <c>egress.requested</c> closed by <c>egress.denied</c> of the preview action that reported it.
/// </summary>
/// <param name="Method">The request's method, such as <c>GET</c>.</param>
/// <param name="Location">The address asked for, the whole URL.</param>
/// <param name="Reason">Why, one of <see cref="PreviewReasons"/>.</param>
/// <param name="Address">The network address that was the reason, when one was.</param>
public sealed record PreviewBlocked(string Method, string Location, string Reason, string? Address = null);
