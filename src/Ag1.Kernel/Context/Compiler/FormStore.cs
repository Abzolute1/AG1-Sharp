using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The forms of one session's messages: each message as it was written, each form that stands in its place at
/// a rung, and the markers. A form that exists is always the one returned — it is read, never worded again —
/// and only a form that does not exist yet is produced by the renderer (design spec §7.12.5, CV-8).
/// Remembering changes nothing a compile returns (CV-5); it is what makes a compile return recorded bytes.
/// </summary>
internal sealed class FormStore
{
    private static readonly Projected Absent = new(null);
    // Originals are dense and one-based, including messages appended after a restore. Keep them out of the sparse reduction index.
    private Projected?[] _originals = [];
    private readonly Dictionary<(long Seq, Rung Rung), Projected> _forms = [];
    private readonly Dictionary<ModelMessage, Projected> _byMessage = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(MarkerKind Kind, long BeforeSeq, string State), Projected> _markers = [];

    /// <summary>Each restored message has one recorded original. Avoid growing both indexes as they arrive.</summary>
    public void Reserve(int originals)
    {
        if (_forms.Count == 0 && _originals.Length == 0)
        {
            _originals = new Projected?[originals];
        }

        _byMessage.EnsureCapacity(originals);
    }

    /// <summary>Takes in a form that exists: a message as it was written, or a recorded form at a rung.</summary>
    public Projected Add(long seq, Rung rung, Projected form)
    {
        if (rung == Rung.Verbatim && seq > _originals.Length && seq <= ContextBudget.MaxMessages)
        {
            // Growing live sessions have the same dense sequence numbers as recovered ones.
            // Bound the index even for a caller supplying arbitrary positions.
            int capacity = Math.Clamp(_originals.Length * 2, 32, ContextBudget.MaxMessages);
            Array.Resize(ref _originals, Math.Max((int)seq, capacity));
        }

        if (Original(seq, rung))
        {
            _originals[seq - 1] = form;
        }
        else
        {
            _forms[(seq, rung)] = form;
        }

        if (form.Message is { } message)
        {
            _byMessage[message] = form;
        }

        return form;
    }

    /// <summary>Takes in a marker that exists.</summary>
    public void AddMarker(MarkerKind kind, long beforeSeq, string state, Projected form)
    {
        _markers[(kind, beforeSeq, state)] = form;
        _byMessage[form.Message!] = form;
    }

    /// <summary>Whether the session has a form whose recorded wording must be used at this rung.</summary>
    public bool Has(long seq, Rung rung) => Known(seq, rung) is not null;

    private bool Original(long seq, Rung rung) => rung == Rung.Verbatim && seq > 0 && seq <= _originals.Length;

    private Projected? Known(long seq, Rung rung) =>
        Original(seq, rung) ? _originals[seq - 1] : _forms.Count == 0 ? null : _forms.GetValueOrDefault((seq, rung));

    /// <summary>The form of <paramref name="item"/> at <paramref name="rung"/>: the one that exists, or a new one from <paramref name="renderer"/>.</summary>
    public Projected Get(BranchItem item, Rung rung, IFormRenderer renderer, string boundary)
    {
        if (Known(item.Seq, rung) is { } known)
        {
            return known;
        }

        // A message that left the projection entirely has no bytes to remember or index.
        if (rung >= Rung.SegmentArchived && renderer is FormRenderer)
        {
            return Absent;
        }

        return Add(item.Seq, rung, rung == Rung.Verbatim ? Projected.Written(item.Written) : Projected.Reduced(renderer.Reduce(item, rung, boundary)));
    }

    /// <summary>The marker of <paramref name="kind"/> written for <paramref name="state"/>: the one that exists, or a new one.</summary>
    public Projected Marker(MarkerKind kind, long beforeSeq, string state, Func<UserMessage> render)
    {
        if (!_markers.TryGetValue((kind, beforeSeq, state), out Projected? known))
        {
            known = Projected.Written(render());
            AddMarker(kind, beforeSeq, state, known);
        }

        return known;
    }

    /// <summary>The form that is exactly this message object; null for a message that is none of this store's.</summary>
    public Projected? Find(ModelMessage message) => _byMessage.GetValueOrDefault(message);

    /// <summary>
    /// The form a projected message is sent as: its form here, or, for the skills kept in view after a marker
    /// (<paramref name="skillsKept"/>, <see cref="SkillPins"/>), one made of it now. Each compile words that message from
    /// what the archived messages hold, so it is no message or marker of the session and has no form here. It had none at all, and
    /// the first archive in a session with a skill failed the turn ("A projected message is not one of the session's forms", the
    /// owner's failed turns of 2026-12-13).
    /// </summary>
    public Projected Sent(ModelMessage message, UserMessage? skillsKept) =>
        Find(message) ?? (ReferenceEquals(message, skillsKept)
            ? Projected.Written(message)
            : throw new InvalidOperationException("A projected message is not one of the session's forms."));

    /// <summary>
    /// Forgets the forms of one message that were produced and never stored: the message was given somewhere
    /// to point to, so what would stand in its place is another text now. Stored forms stay.
    /// </summary>
    public void Forget(long seq)
    {
        foreach (Rung rung in Enum.GetValues<Rung>())
        {
            if (rung != Rung.Verbatim && _forms.TryGetValue((seq, rung), out Projected? form) && !form.IsStored)
            {
                Drop(_forms, (seq, rung), form);
            }
        }
    }

    /// <summary>Forgets every form of one message: the message itself was taken out of the branch again.</summary>
    public void Remove(long seq)
    {
        if (Original(seq, Rung.Verbatim))
        {
            if (_originals[seq - 1]?.Message is { } message)
            {
                _byMessage.Remove(message);
            }

            _originals[seq - 1] = null;
        }

        foreach (Rung rung in Enum.GetValues<Rung>())
        {
            if (_forms.TryGetValue((seq, rung), out Projected? form))
            {
                Drop(_forms, (seq, rung), form);
            }
        }
    }

    /// <summary>Forgets the markers that were tried during a compile and are neither stored nor among <paramref name="kept"/>.</summary>
    public void ForgetMarkersExcept(IReadOnlyCollection<Projected> kept)
    {
        foreach (((MarkerKind, long, string) key, Projected form) in _markers.Where(entry => !entry.Value.IsStored && !kept.Contains(entry.Value)).ToArray())
        {
            Drop(_markers, key, form);
        }
    }

    private void Drop<TKey>(Dictionary<TKey, Projected> from, TKey key, Projected form)
        where TKey : notnull
    {
        from.Remove(key);
        if (form.Message is { } message)
        {
            _byMessage.Remove(message);
        }
    }
}
