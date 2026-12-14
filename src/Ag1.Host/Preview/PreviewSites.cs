using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Host.Egress;
using Ag1.Host.Sessions;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Preview;

/// <summary>
/// The network record of the preview (P9.3 rule 6; plan revision 167, row D-P8-90): what a page in the preview may load from an address
/// other than its own. The desktop asks for every such request before it lets it go. An address that leads to this computer or its network
/// (loopback other than the preview's own, private, link-local and every other range the egress refuses) is refused in every level, as is
/// anything but https. A public site is refused in Locked down; in Full access it loads; in Standard the user is asked once for each site
/// and folder, and the answer is kept. After the chat has read untrusted content (and reading the page itself is such), a public site is
/// asked about in Standard and Full access alike, once for each site in that chat.
/// </summary>
internal sealed class PreviewSites
{
    /// <summary>How long the user has to answer before the site is refused.</summary>
    public static readonly TimeSpan AnswerTime = TimeSpan.FromMinutes(2);

    private readonly SessionDirectory _sessions;
    private readonly IJournalReader _reader;
    private readonly IEgressResolver _resolver;
    private readonly PreviewSiteMemory _memory;
    private readonly IIdSource _ids;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<(SessionId Session, string Origin), bool> _answered = new();
    private readonly ConcurrentDictionary<(SessionId Session, string Origin), Task<bool>> _asking = new();

    public PreviewSites(SessionDirectory sessions, IJournalReader reader, IEgressResolver resolver, PreviewSiteMemory memory, IIdSource ids, TimeProvider time)
    {
        _sessions = sessions;
        _reader = reader;
        _resolver = resolver;
        _memory = memory;
        _ids = ids;
        _time = time;
    }

    /// <summary>Whether the page of <paramref name="asked"/>'s session may load from its address; the user may be asked first.</summary>
    public async Task<PreviewSiteResultBody> DecideAsync(PreviewSiteBody asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        if (!EgressDestination.TryParse(asked.Location, out EgressDestination destination) || destination.Scheme is not ("http" or "https"))
        {
            return Refused(PreviewReasons.NotAllowed);
        }

        // An address written out is judged as it is; a name over plain http is refused before it is looked up, and so is a name the public
        // Internet would not know (localhost, one label, .local and the other names of a machine or a site), since asking about it asks the
        // local network (§7.6 destination rule 2).
        bool https = string.Equals(destination.Scheme, "https", StringComparison.Ordinal);
        if (!destination.HostIsLiteral && !EgressNames.IsPublic(destination.Host))
        {
            return Refused(PreviewReasons.PrivateAddress, destination.Host);
        }

        if ((https || destination.HostIsLiteral) && await PrivateAddressAsync(destination, cancellationToken).ConfigureAwait(false) is { } address)
        {
            return Refused(PreviewReasons.PrivateAddress, address);
        }

        if (!https)
        {
            return Refused(PreviewReasons.NotAllowed);
        }

        SessionEntry entry = await _sessions.LoadAsync(asked.SessionId, cancellationToken).ConfigureAwait(false);
        SessionSummary summary = await entry.Actor.DescribeAsync().ConfigureAwait(false);
        SessionMode mode = summary.Mode ?? (await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false)).Mode;
        if (Decide(mode, summary.Tainted, _answered.TryGetValue((asked.SessionId, destination.Origin), out bool before) ? before : null, _memory.Allows(summary.WorkspaceId, destination.Origin)) is { } decided)
        {
            return decided ? new PreviewSiteResultBody(true) : Refused(PreviewReasons.SiteRefused);
        }

        // A page asks for many things of one site at once; the user is asked once, and every request waits for that answer.
        (SessionId, string) key = (asked.SessionId, destination.Origin);
        Task<bool> asking = _asking.GetOrAdd(key, _ => AskOnceAsync(entry.Presenter, key, summary, destination, cancellationToken));
        bool allowed;
        try
        {
            allowed = await asking.ConfigureAwait(false);
        }
        finally
        {
            _ = _asking.TryRemove(KeyValuePair.Create(key, asking));
        }

        return allowed ? new PreviewSiteResultBody(true) : Refused(PreviewReasons.SiteRefused);
    }

    private async Task<bool> AskOnceAsync(RemoteApprovalPresenter presenter, (SessionId Session, string Origin) key, SessionSummary summary, EgressDestination destination, CancellationToken cancellationToken)
    {
        bool allowed = await AskAsync(presenter, destination, summary.Tainted, cancellationToken).ConfigureAwait(false);
        _answered[key] = allowed;
        if (allowed && !summary.Tainted)
        {
            _memory.Allow(summary.WorkspaceId, destination.Origin);
        }

        return allowed;
    }

    /// <summary>
    /// The rule for a public https site, without asking: true to load, false to refuse, null to ask the user. <paramref name="answered"/> is
    /// the user's answer for the site in this chat, <paramref name="remembered"/> whether they allowed it for the folder.
    /// </summary>
    internal static bool? Decide(SessionMode mode, bool tainted, bool? answered, bool remembered) => mode switch
    {
        SessionMode.Standard or SessionMode.FullAccess or SessionMode.Autonomous when answered is { } said => said,
        SessionMode.FullAccess when !tainted => true,
        SessionMode.Standard or SessionMode.Autonomous when !tainted && remembered => true,
        SessionMode.Standard or SessionMode.FullAccess or SessionMode.Autonomous => null,
        _ => false,
    };

    /// <summary>The first address of the destination that is not public, as text; null when every one is.</summary>
    private async Task<string?> PrivateAddressAsync(EgressDestination destination, CancellationToken cancellationToken)
    {
        IReadOnlyList<IPAddress> addresses;
        if (destination.HostIsLiteral && IPAddress.TryParse(destination.Host.Trim('[', ']'), out IPAddress? literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await _resolver.ResolveAsync(destination.Host, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception unresolved) when (unresolved is System.Net.Sockets.SocketException or ArgumentException)
            {
                addresses = [];
            }
        }

        // A name with no address can lead nowhere now; it is refused too, since it may lead anywhere a moment later.
        return addresses.Count == 0 ? destination.Host : addresses.FirstOrDefault(static address => !EgressAddressRules.IsPublic(address.GetAddressBytes()))?.ToString();
    }

    private async Task<bool> AskAsync(RemoteApprovalPresenter presenter, EgressDestination destination, bool tainted, CancellationToken cancellationToken)
    {
        var digest = Sha256Digest.Compute(Encoding.UTF8.GetBytes("preview.site\n" + destination.Origin));
        var view = new ApprovalView(
            ApprovalId.New(_ids),
            digest,
            "preview",
            Tier: null,
            ToolEffect.Network,
            [new ApprovalField("Site", destination.Origin)],
            [tainted ? AskReason.TaintedEgress : AskReason.NewNetworkOrigin],
            _time.GetUtcNow() + AnswerTime,
            tainted);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(AnswerTime);
        try
        {
            ApprovalAnswer answer = await presenter.PresentAsync(view, limit.Token).ConfigureAwait(false);
            return answer.Decision == ApprovalDecision.Approve && answer.ActionDigest == digest;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static PreviewSiteResultBody Refused(string reason, string? address = null) => new(false, reason, address);
}
