using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary><c>edit</c>: replaces exact text in a file that is in the state the call expects (design spec P3.4 contract 8).</summary>
/// <remarks>
/// A file that changed since the session last read or wrote it (2026-12-11). The precondition exists so that the model does not
/// overwrite content it has not seen. An edit overwrites only its old texts, which the model gives whole, so an edit each of whose old
/// texts occurs exactly once in the file as it is now shows that the model's view of each place it changes is current: it is made, and
/// the receipt records the state it was made on and the state the call expected. It is not made when an edit replaces every occurrence
/// (one the model has not seen would be replaced too), when an edit cannot apply, when the file is not text, or, in the run that
/// changes the file, unless the Kernel's dry run found the file in this very state (so that the change made is the change shown and
/// approved). A refused model is told to read the file again, which always gives the next call the state it needs. A <c>write</c>
/// replaces the whole file and stays guarded by the precondition alone.
/// </remarks>
internal sealed class EditTool : ITool
{
    // Room for the lines above the diff: what was done and the two digests.
    private const int HeaderReserveBytes = 1_024;

    public string Name => ToolNames.Edit;

    public ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        EditArguments call = ToolJson.ReadArguments<EditArguments>(arguments.Span);
        if (!ExpectedDigest.TryParse(call.ExpectedSha256, out Sha256Digest? expected) || expected is null)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "expectedSha256 is the sha256 read returned for the file (64 lowercase hex digits).");
        }

        bool preview = call.Preview == true;
        byte[]? current = FileChange.ReadCurrent(context.Workspace, call.Path);
        Sha256Digest? found = current is null ? null : Sha256Digest.Compute(current);
        bool changed = found != expected;
        EditData empty = Shape(preview, 0, 0, string.Empty, -1, [], context);
        if (current is null)
        {
            return Refused(call.Path, found, expected, empty with { Changed = EditData.Missing, Expected = ExpectedDigest.Format(expected) });
        }

        if (changed && (TextFile.LooksBinary(current) || !TextFile.TryDecode(current, out _, out _)))
        {
            // Of a changed file that cannot be checked as text, nothing is said beyond its state.
            return Refused(call.Path, found, expected, empty);
        }

        if (TextFile.LooksBinary(current))
        {
            throw new ToolException(ErrorCodes.FileNotText, $"'{FileChange.Display(call.Path)}' is not a text file (it holds NUL characters); edit changes only text. Nothing was changed.");
        }

        if (!TextFile.TryDecode(current, out string text, out TextEncoding encoding))
        {
            // Rewriting it in another encoding would change every byte that is not ASCII, so it is not done behind the model's back.
            throw new ToolException(
                ErrorCodes.FileNotText,
                $"'{FileChange.Display(call.Path)}' is not well-formed {encoding.Name}{(encoding.IsUtf16 ? string.Empty : " (perhaps a legacy code page such as Windows-1252)")}; "
                + "edit keeps a file's encoding and cannot do so here. Nothing was changed. Replace the file whole with write (it is then UTF-8), or convert it with shell first.");
        }

        EditOutcome edited = EditEngine.Apply(text, call.Edits);
        if (changed)
        {
            string? why = edited.Failure is not null ? EditData.Edits
                : call.Edits.Any(static edit => edit.ReplaceAll == true) ? EditData.ReplaceAll
                : !preview && !string.Equals(call.PreviewedSha256, ExpectedDigest.Format(found), StringComparison.Ordinal) ? EditData.Moved
                : null;
            if (why is not null)
            {
                return Refused(call.Path, found, expected, Shape(preview, 0, 0, string.Empty, edited.FailedEdit, edited.Candidates, context) with
                {
                    Checks = string.Equals(why, EditData.Edits, StringComparison.Ordinal) ? edited.Checks : null,
                    Changed = why,
                    Expected = ExpectedDigest.Format(expected),
                });
            }
        }

        if (edited.Failure is { } failure)
        {
            var target = new Contracts.Tools.TargetChange(FileChange.Display(call.Path), found, After: null);
            EditData refused = Shape(preview, 0, 0, string.Empty, edited.FailedEdit, edited.Candidates, context) with { Checks = edited.Checks };
            return ValueTask.FromResult(ToolOutcome.Failed(failure, target, ToolJson.WriteData(refused)));
        }

        byte[] updated = TextFile.Encode(edited.Text, encoding);
        if (updated.Length > WorkspaceHandle.MaxWriteBytes)
        {
            throw new WorkspacePathException(ErrorCodes.PathLimitExceeded, $"A write is at most {WorkspaceHandle.MaxWriteBytes} bytes.");
        }

        string diff = UnifiedDiff.Create(call.Path, text, edited.Text);
        EditData made = Shape(preview, updated.Length, edited.Replacements, diff, -1, [], context);
        if (changed)
        {
            // The receipt's before is the state the edit was made on; the call's expected state is kept beside it (2026-12-11).
            made = made with { Changed = EditData.Applied, Expected = ExpectedDigest.Format(expected) };
        }

        return FileChange.ApplyAsync(context, call.Path, current, updated, diff, preview, ToolJson.WriteData(made), cancellationToken);
    }

    private static ValueTask<ToolOutcome> Refused(string path, Sha256Digest? found, Sha256Digest? expected, EditData data) =>
        ValueTask.FromResult(FileChange.Conflict(path, found, expected, ToolJson.WriteData(data)));

    /// <summary>The result data. The receipt keeps as much of the diff as the model will be shown; the whole diff is an output stream.</summary>
    private static EditData Shape(bool preview, long bytes, int replacements, string diff, int failedEdit, IReadOnlyList<EditCandidate> candidates, ToolContext context)
    {
        string shown = TextFile.Prefix(diff, context.ResultBudgetBytes - HeaderReserveBytes);
        if (shown.Length < diff.Length)
        {
            // Cut at a line, so that the part shown is still a well-formed beginning of the diff.
            shown = shown[..(shown.LastIndexOf('\n') + 1)];
        }

        return new EditData(preview, bytes, replacements, shown, shown.Length < diff.Length, failedEdit, candidates);
    }
}
