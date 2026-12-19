using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.Pipes;

/// <summary>Check the connection role and method availability before decoding any request body.</summary>
internal static class MethodAccess
{
    public static void Check(ClientConnection from, string method)
    {
        if (!from.IsOwner && OwnerOnly(method))
        {
            throw NotOwner(from, method);
        }

        if (UiMethods.NotYetAvailable.Contains(method, StringComparer.Ordinal))
        {
            throw new Ag1Exception(ErrorCodes.MethodUnavailable, $"'{method}' is not available in this build.");
        }
    }

    private static bool OwnerOnly(string method) =>
        UiMethods.OwnerOnly.Contains(method, StringComparer.Ordinal)
        || LocalMethods.OwnerOnly.Contains(method, StringComparer.Ordinal)
        || ConnectionMethods.IsOwnerOnly(method)
        || PreviewMethods.OwnerOnly.Contains(method, StringComparer.Ordinal)
        || OutputMethods.OwnerOnly.Contains(method, StringComparer.Ordinal)
        || MemoryRequests.OwnerOnly(method);

    /// <summary>The refusal of an owner-only method from another connection: what is the owner's, and where to do it (row D-P8-115 for goals).</summary>
    private static Ag1Exception NotOwner(ClientConnection from, string method)
    {
        string because = from.RoleReason is { } reason ? $"{from.Role}, because {reason}" : from.Role;
        return new Ag1Exception(ErrorCodes.RoleNotPermitted, method is UiMethods.GoalPause or UiMethods.GoalResume
            ? $"Pausing a goal, resuming it and changing its limits are the owner's. Do it from the desktop app, or from ag1s at a console whose input and output are not redirected; this connection is {because}."
            : method is UiMethods.GoalContinue
                ? $"Continuing an executing goal is the owner's. Do it from the desktop app, or from ag1s at a console whose input and output are not redirected; this connection is {because}."
            : method is UiMethods.GoalSay
                ? $"A message to a goal is the owner's: the model reads it as the owner's words. Give it from ag1s at a console whose input and output are not redirected; this connection is {because}."
            : $"'{method}' is accepted only from an owner connection; this one is {because}.");
    }
}
