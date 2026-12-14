using System.Globalization;
using Ag1.Security.Windows.Paths;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools;

/// <summary>What a walk left out: what its ignore rules left out, and the folders it could not search in full.</summary>
internal sealed class WalkState
{
    private const int MaxExamples = 5;

    private readonly List<string> _examples = [];
    private readonly List<string> _notes = [];
    private readonly List<string> _cut = [];
    private int _ignored;
    private int _tooDeep;
    private int _unlisted;

    /// <summary>Notes an entry the ignore rules left out; a folder's path ends in <c>/</c>.</summary>
    public void Ignore(string path)
    {
        _ignored++;
        if (_examples.Count < MaxExamples)
        {
            _examples.Add(path);
        }
    }

    /// <summary>Notes a folder not entered because it lies deeper than a walk may go.</summary>
    public void TooDeep() => _tooDeep++;

    /// <summary>Notes a folder that could not be listed.</summary>
    public void Unlisted() => _unlisted++;

    /// <summary>Notes a folder of which only the first entries were listed.</summary>
    public void Cut(string path) => _cut.Add(path.Length == 0 ? "." : path);

    /// <summary>Notes another reason the walk was not what the call asked for.</summary>
    public void Note(string note) => _notes.Add(note);

    /// <summary>What the walk left out; null when it left out nothing.</summary>
    public SearchCoverage? Coverage()
    {
        var notes = new List<string>(_notes);
        if (_cut.Count > 0)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"only the first {WorkspaceHandle.MaxListEntries} entries of {string.Join(", ", _cut.Take(MaxExamples))}{(_cut.Count > MaxExamples ? " and others" : string.Empty)} were searched: give a path below them"));
        }

        if (_tooDeep > 0)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"{_tooDeep} folders deeper than {WorkspaceHandle.MaxRecursionDepth} levels were not searched: give a deeper path"));
        }

        if (_unlisted > 0)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"{_unlisted} folders could not be listed and were not searched"));
        }

        return _ignored == 0 && notes.Count == 0 ? null : new SearchCoverage(_ignored, [.. _examples], notes);
    }
}
