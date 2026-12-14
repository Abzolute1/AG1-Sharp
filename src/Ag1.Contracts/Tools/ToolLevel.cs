namespace Ag1.Contracts.Tools;

/// <summary>
/// What a tool's catalog says of a receipt that succeeded but is not simply complete (plan revision 77,
/// design notes C22): it found nothing, or it could not do what it was asked.
/// </summary>
/// <param name="Level">One of the levels of <c>CallLevels</c>: <c>notice</c> or <c>unavailable</c>.</param>
/// <param name="Note">What happened, in words, for the reader.</param>
public sealed record ToolLevel(string Level, string Note);
