using Ag1.Contracts.Events;

namespace Ag1.Kernel.Skills;

/// <summary>
/// The skills loaded in a session (skills of 2026-12-10), from its <c>skill.loaded</c> events: each name once, in the order it was first
/// loaded. The tail names them on one line; their text is in the history, or re-attached after a marker, never in the tail. And the
/// skills suggested at the start of the current turn, until the turn ends or the model reads one.
/// </summary>
internal sealed class SkillsInUse
{
    private readonly List<string> _names = [];
    private List<string> _suggested = [];

    /// <summary>The skills suggested at the start of the current turn that were not read since; empty at the next turn's start.</summary>
    public IReadOnlyList<string> Suggested => _suggested;

    /// <summary>The names, in the order each was first loaded.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>Takes in one of the session's events.</summary>
    public void Observe(EventPayload payload)
    {
        switch (payload)
        {
            case TurnStarted:
                _suggested = [];
                break;
            case SkillSuggested suggested:
                _suggested = [.. suggested.Names];
                break;
            case SkillLoaded loaded:
                if (!_names.Contains(loaded.Name, StringComparer.Ordinal))
                {
                    _names.Add(loaded.Name);
                }

                // The suggestion is done with once the model reads one of the skills it named.
                _suggested = _suggested.Contains(loaded.Name, StringComparer.Ordinal) ? [] : _suggested;
                break;
        }
    }
}
