using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Context;

/// <summary>
/// What was just produced and the journal does not hold yet: the bytes to store, each once, and the events
/// that name them. The bytes go to the blob store first; only then are the events appended, so that nothing in
/// the journal refers to content that is not stored (design spec §7.12.5, CV-8).
/// </summary>
internal sealed class PendingRecords
{
    private readonly HashSet<Sha256Digest> _held;
    private readonly Dictionary<Sha256Digest, byte[]> _blobs = [];
    private readonly List<Projected> _forms = [];

    /// <summary>Creates an empty set for a session whose blob store is known to hold <paramref name="held"/>.</summary>
    public PendingRecords(HashSet<Sha256Digest> held) => _held = held;

    /// <summary>The artifacts to record.</summary>
    public List<EventPayload> Artifacts { get; } = [];

    /// <summary>The replay boundary, when this is where recording begins, and the messages that join the conversation.</summary>
    public List<EventPayload> Recorded { get; } = [];

    /// <summary>The content to store.</summary>
    public IReadOnlyCollection<byte[]> Blobs => _blobs.Values;

    /// <summary>Whether there is nothing to store and nothing to journal.</summary>
    public bool IsEmpty => _blobs.Count == 0 && Artifacts.Count == 0 && Recorded.Count == 0;

    /// <summary>The digests of the projection's stored forms, added to this batch, and their bytes.</summary>
    public (List<Sha256Digest> Digests, long Bytes) AddForms(FormStore store, IReadOnlyList<ModelMessage> projection, UserMessage? skillsKept)
    {
        long bytes = 0;
        var digests = new List<Sha256Digest>(projection.Count + 1);
        foreach (ModelMessage message in projection)
        {
            Projected form = store.Sent(message, skillsKept);
            Add(form);
            digests.Add(form.Encoded.Digest);
            bytes += form.Encoded.Bytes;
        }

        return (digests, bytes);
    }

    /// <summary>Adds an artifact with its content.</summary>
    public void Add(ArtifactRecorded artifact, byte[] content)
    {
        Artifacts.Add(artifact);
        Add(artifact.Sha256, content);
    }

    /// <summary>Adds content to store under <paramref name="digest"/>, unless the blob store holds it.</summary>
    public void Add(Sha256Digest digest, byte[] content)
    {
        if (!_held.Contains(digest))
        {
            _blobs[digest] = content;
        }
    }

    /// <summary>A form is about to be named by the journal: its bytes are stored unless they are already.</summary>
    public void Add(Projected form)
    {
        if (form.IsStored || form.Message is null)
        {
            return;
        }

        _forms.Add(form);
        Add(form.Encoded.Digest, form.Bytes());
    }

    /// <summary>The blob store has taken everything in: the forms are stored forms from now on.</summary>
    public void MarkStored()
    {
        foreach (Projected form in _forms)
        {
            form.MarkStored();
        }

        _held.UnionWith(_blobs.Keys);
    }
}
