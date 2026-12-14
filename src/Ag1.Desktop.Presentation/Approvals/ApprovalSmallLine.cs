using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// The one line of the small approval card (the owner's decision of 2026-12-13): what is asked, made by AG1 from what the Host and the
/// Kernel know, never from the model's words. A shell call's own <c>description</c>, written by the model, is never used: a model steered
/// by a web page could call a harmful command "run the tests". The line names the tool's kind, the subject, the reason, and at most a
/// value the Host fixed or the action itself names exactly (a path, a site's host, the program names the sandbox's receipt gave).
/// Sentence case, no full stop.
/// </summary>
public static class ApprovalSmallLine
{
    /// <summary>The most program names the line gives before "and N more".</summary>
    public const int MaxPrograms = 2;

    private const string RunsPrefix = "The sandbox stopped it: it runs ";
    private const string RunsSuffix = ", which the sandbox cannot find but your own PATH has.";

    /// <summary>The line for <paramref name="view"/>.</summary>
    public static string Of(ApprovalViewModel view)
    {
        ArgumentNullException.ThrowIfNull(view);
        ApprovalRequestedBody request = view.Request;
        if (!string.Equals(request.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal))
        {
            return OfSubject(request);
        }

        bool outside = request.Reasons.Contains(AskReason.FullRights) || request.Tier == ContainmentTier.HostControl;
        return request.Tool switch
        {
            "shell" when outside => "Run " + Programs(view) + " outside the sandbox",
            "shell" => "Run a command in the sandbox",
            "job" when outside => "Start a job outside the sandbox",
            "job" => "Start a job in the sandbox",
            "write" or "edit" when request.Reasons.Contains(AskReason.ProtectedPath) => "Change the protected file " + Value(view, "Path", "in this folder"),
            "write" => "Write " + Value(view, "Path", "a file"),
            "edit" => "Edit " + Value(view, "Path", "a file"),
            "memory" when Has(view, ApprovalCard.MemoryLabel) => "Remember something about you",
            "memory" when view.Fields.Any(static field => string.Equals(field.Label, "scope", StringComparison.Ordinal) && string.Equals(field.Text, "user", StringComparison.Ordinal)) => "Change what is kept about you",
            "memory" => "Change what this folder remembers",
            "web_fetch" => "Fetch a page from " + Host(view, "Page", "Page URL", "URL"),
            "web_search" => "Search the web",
            "web_download" => "Download a picture from " + Host(view, "Image URL"),
            "preview" => "Let the preview load from " + Host(view, "Site", "Page", "Script"),
            "submit_plan" => "Accept a plan",
            _ when request.Reasons.Contains(AskReason.McpTool) => "Use the connected tool " + request.Tool,
            _ => Plain(view.Question),
        };
    }

    /// <summary>The program names a full-rights question's "Why" gives from the sandbox's receipt, as the line says them.</summary>
    public static string Programs(ApprovalViewModel view)
    {
        ArgumentNullException.ThrowIfNull(view);
        IReadOnlyList<string> names = ProgramsOf(view);
        return names.Count switch
        {
            0 => "a command",
            1 => names[0],
            2 => names[0] + " and " + names[1],
            _ => string.Join(", ", names.Take(MaxPrograms)) + " and " + (names.Count - MaxPrograms).ToString(CultureInfo.CurrentCulture) + " more",
        };
    }

    /// <summary>The names the Kernel's "Why" says the sandbox could not find; none for any other reason.</summary>
    public static IReadOnlyList<string> ProgramsOf(ApprovalViewModel view)
    {
        ArgumentNullException.ThrowIfNull(view);
        ApprovalFieldItem? why = view.Fields.FirstOrDefault(static field => string.Equals(field.Label, ApprovalCard.WhyLabel, StringComparison.Ordinal));
        string text = why?.Text ?? string.Empty;
        if (!view.Request.Reasons.Contains(AskReason.FullRights)
            || !text.StartsWith(RunsPrefix, StringComparison.Ordinal) || !text.EndsWith(RunsSuffix, StringComparison.Ordinal)
            || text.Length <= RunsPrefix.Length + RunsSuffix.Length)
        {
            return [];
        }

        return [.. text[RunsPrefix.Length..^RunsSuffix.Length].Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    private static string OfSubject(ApprovalRequestedBody request) => request.Subject switch
    {
        ApprovalSubjects.WorkspaceGrant => "Grant a workspace",
        ApprovalSubjects.WorkspaceRevoke => "Revoke a workspace",
        ApprovalSubjects.ToolchainGrant => "Let the sandbox use a toolchain",
        ApprovalSubjects.ToolchainRevoke => "Revoke a toolchain",
        ApprovalSubjects.PolicySet => "Change the policy",
        ApprovalSubjects.SecretSet => "Store a key",
        ApprovalSubjects.SecretDelete => "Remove a key",
        ApprovalSubjects.HostUninstall => "Undo what AG1 Sharp set up on this PC",
        ApprovalSubjects.SessionMode => "Change the session's mode",
        ApprovalSubjects.GoalReview => "Confirm your review of the goal",
        ApprovalSubjects.GoalResume => "Resume the goal",
        ApprovalSubjects.BudgetResolve => "Review the goal's unresolved usage",
        ApprovalSubjects.VerifierActivate => "Activate a verifier",
        ApprovalSubjects.Undo => "Undo a change",
        ApprovalSubjects.McpRegister => "Add a connected tool server",
        _ => "Answer a question from AG1 Sharp",
    };

    private static bool Has(ApprovalViewModel view, string label) => view.Fields.Any(field => string.Equals(field.Label, label, StringComparison.Ordinal));

    private static string Value(ApprovalViewModel view, string label, string otherwise) =>
        view.Fields.FirstOrDefault(field => string.Equals(field.Label, label, StringComparison.Ordinal)) is { Text.Length: > 0 } field ? OneLine(field.Text) : otherwise;

    private static string Host(ApprovalViewModel view, params string[] labels)
    {
        foreach (string label in labels)
        {
            if (view.Fields.FirstOrDefault(field => string.Equals(field.Label, label, StringComparison.Ordinal)) is { } field
                && Uri.TryCreate(field.Text.Trim(), UriKind.Absolute, out Uri? uri) && uri.Host.Length > 0)
            {
                return uri.IdnHost;
            }
        }

        return "the web";
    }

    private static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string Plain(string question) => question.TrimEnd('?').Trim();
}
