using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.Skills;

/// <summary>
/// Answers the <see cref="SkillMethods"/> (skills of 2026-12-10), the last family the router tries. The router has already refused an
/// owner-only method to an automation connection. Reading and hashing folders runs on a worker thread, so the pipe keeps answering.
/// </summary>
internal static class SkillRequests
{
    /// <summary>Answers one request of <paramref name="library"/> with the body of its response.</summary>
    /// <exception cref="FrameProtocolException">The method is not one of this protocol.</exception>
    public static Task<JsonElement> DispatchAsync(SkillLibrary? library, string method, Envelope request, CancellationToken cancellationToken)
    {
        if (!SkillMethods.All.Contains(method, StringComparer.Ordinal))
        {
            throw new FrameProtocolException(ErrorCodes.UnknownKindOrMethod, "The method is not known.");
        }

        SkillLibrary skills = library ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without skills.");
        return Task.Run(() => Answer(skills, method, request), cancellationToken);
    }

    /// <summary>A skill as a list shows it.</summary>
    public static SkillSummaryBody Summary(SkillEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Kernel.Skills.SkillDocument? skill = entry.Folder.Skill;
        return new SkillSummaryBody(entry.Name, skill?.Description ?? string.Empty, entry.State, entry.Source, skill?.ModelInvocable ?? false, skill?.UserInvocable ?? false, skill?.ArgumentHint, entry.Problem, entry.Changed, entry.Note);
    }

    /// <summary>A skill in full.</summary>
    public static SkillShowBody Show(SkillEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Kernel.Skills.SkillDocument? skill = entry.Folder.Skill;
        return new SkillShowBody(
            Summary(entry),
            entry.Folder.Path,
            [.. entry.Folder.Files.Select(static file => new SkillFileBody(file.Path, file.Bytes))],
            skill?.Notes ?? [],
            entry.Folder.Digest,
            skill?.Body,
            skill?.License,
            skill?.Compatibility,
            skill is { Metadata.Count: > 0 } ? skill.Metadata.GroupBy(static pair => pair.Key, StringComparer.Ordinal).ToDictionary(static group => group.Key, static group => group.Last().Value, StringComparer.Ordinal) : null);
    }

    private static JsonElement Answer(SkillLibrary library, string method, Envelope request) => method switch
    {
        SkillMethods.List => IpcBody.Encode(List(library)),
        SkillMethods.Show => IpcBody.Encode(Show(Named(library, request, static (library, named) => library.Find(named.Name, named.From)))),
        SkillMethods.Install => IpcBody.Encode(Show(library.Install(IpcBody.Decode<SkillInstallBody>(request.Body)))),
        SkillMethods.Enable => IpcBody.Encode(Show(Named(library, request, static (library, named) => library.Enable(named.Name, named.From)))),
        SkillMethods.Folders => Changed(library, () => Folders(library, IpcBody.Decode<SkillFoldersBody>(request.Body))),
        SkillMethods.Disable => Changed(library, () => library.Disable(IpcBody.Decode<SkillRefBody>(request.Body).Name)),
        SkillMethods.Remove => Changed(library, () => library.Remove(IpcBody.Decode<SkillRefBody>(request.Body).Name)),
        _ => throw new Ag1Exception(ErrorCodes.MethodUnavailable, $"'{method}' is not available in this build."),
    };

    /// <summary>Every skill, and where they are listed from.</summary>
    public static SkillListBody List(SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        IReadOnlyList<string> unlisted = SkillSources.Unlisted(library.States, library.Home);
        return new SkillListBody([.. library.Scan().Select(Summary)], library.Store, library.States.UserFolders ? true : null, library.States.Projects is { Count: > 0 } projects ? projects : null, unlisted.Count == 0 ? null : unlisted);
    }

    private static SkillEntry Named(SkillLibrary library, Envelope request, Func<SkillLibrary, SkillRefBody, SkillEntry> act) =>
        act(library, IpcBody.Decode<SkillRefBody>(request.Body));

    private static void Folders(SkillLibrary library, SkillFoldersBody folders)
    {
        if (folders.UserFolders is { } on)
        {
            library.ListUserFolders(on);
        }

        if (folders.Approve is { } approve)
        {
            library.ApproveProject(approve, approved: true);
        }

        if (folders.Withdraw is { } withdraw)
        {
            library.ApproveProject(withdraw, approved: false);
        }
    }

    /// <summary>Makes a change and answers with every skill as it is after it.</summary>
    private static JsonElement Changed(SkillLibrary library, Action change)
    {
        change();
        return IpcBody.Encode(List(library));
    }
}
