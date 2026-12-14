using System.Text.Json;

namespace Ag1.Host.Skills;

/// <summary>
/// Which skills the owner enabled, kept in <c>skills.json</c> in the data folder (skills of 2026-12-10). Read once and written whole, then
/// moved into place, so that a reader never sees half of it; a file that cannot be read is as if no skill had been enabled, which serves
/// none, and the next change writes it again. Without a data folder the states live in memory only. Thread-safe.
/// </summary>
internal sealed class SkillStates
{
    private readonly Lock _gate = new();
    private readonly string? _path;
    private SkillsFileBody? _file;

    /// <summary>States kept in <paramref name="dataDirectory"/>; in memory only when it is null.</summary>
    public SkillStates(string? dataDirectory) => _path = dataDirectory is null ? null : Path.Combine(dataDirectory, "skills.json");

    /// <summary>The skill named <paramref name="name"/> as it was enabled; null when it is not.</summary>
    public EnabledSkill? Of(string name)
    {
        lock (_gate)
        {
            return File().Enabled?.GetValueOrDefault(name);
        }
    }

    /// <summary>Every enabled skill, by name.</summary>
    public IReadOnlyDictionary<string, EnabledSkill> All
    {
        get
        {
            lock (_gate)
            {
                return File().Enabled ?? new Dictionary<string, EnabledSkill>(StringComparer.Ordinal);
            }
        }
    }

    /// <summary>Whether the skills of the owner's own folders are listed (slice 6); off until the owner turns it on.</summary>
    public bool UserFolders
    {
        get
        {
            lock (_gate)
            {
                return File().UserFolders == true;
            }
        }

        set
        {
            lock (_gate)
            {
                Write(File() with { UserFolders = value ? true : null });
            }
        }
    }

    /// <summary>The workspaces whose skill folders the owner approved, by full path.</summary>
    public IReadOnlyList<string> Projects
    {
        get
        {
            lock (_gate)
            {
                return File().Projects ?? [];
            }
        }
    }

    /// <summary>The bundled skills the owner disabled, by name.</summary>
    public IReadOnlyList<string> Withheld
    {
        get
        {
            lock (_gate)
            {
                return File().Withheld ?? [];
            }
        }
    }

    /// <summary>Records the bundled skill <paramref name="name"/> as disabled by the owner, or, with <paramref name="withheld"/> false, as not.</summary>
    public void Withhold(string name, bool withheld)
    {
        lock (_gate)
        {
            SkillsFileBody file = File();
            List<string> names = [.. (file.Withheld ?? []).Where(one => !string.Equals(one, name, StringComparison.Ordinal))];
            if (withheld)
            {
                names.Add(name);
            }

            Write(file with { Withheld = names.Count == 0 ? null : [.. names.Order(StringComparer.Ordinal)] });
        }
    }

    /// <summary>Records the workspace <paramref name="root"/>'s skill folders as approved, or, with <paramref name="approved"/> false, as not.</summary>
    public void Approve(string root, bool approved)
    {
        lock (_gate)
        {
            SkillsFileBody file = File();
            List<string> projects = [.. (file.Projects ?? []).Where(project => !string.Equals(project, root, StringComparison.OrdinalIgnoreCase))];
            if (approved)
            {
                projects.Add(root);
            }

            Write(file with { Projects = projects.Count == 0 ? null : [.. projects.Order(StringComparer.OrdinalIgnoreCase)] });
        }
    }

    /// <summary>Records <paramref name="name"/> as enabled as <paramref name="skill"/>, or, with null, as not enabled.</summary>
    public void Set(string name, EnabledSkill? skill)
    {
        lock (_gate)
        {
            SkillsFileBody file = File();
            var enabled = new Dictionary<string, EnabledSkill>(file.Enabled ?? new Dictionary<string, EnabledSkill>(StringComparer.Ordinal), StringComparer.Ordinal);
            if (skill is null)
            {
                enabled.Remove(name);
            }
            else
            {
                enabled[name] = skill;
            }

            Write(file with { Enabled = enabled.Count == 0 ? null : enabled });
        }
    }

    private SkillsFileBody File()
    {
        if (_file is { } known)
        {
            return known;
        }

        _file = new SkillsFileBody(SkillsFileBody.CurrentVersion);
        if (_path is null || !System.IO.File.Exists(_path))
        {
            return _file;
        }

        try
        {
            if (JsonSerializer.Deserialize(System.IO.File.ReadAllBytes(_path), SkillsJsonContext.Default.SkillsFileBody) is { Version: SkillsFileBody.CurrentVersion } read)
            {
                _file = read;
            }
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            // The Host's own record: what cannot be read is as if no skill had been enabled, so none is served.
        }

        return _file;
    }

    private void Write(SkillsFileBody file)
    {
        if (_path is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temporary = _path + ".new";
            System.IO.File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(file, SkillsJsonContext.Default.SkillsFileBody));
            System.IO.File.Move(temporary, _path, overwrite: true);
        }

        _file = file;
    }
}
