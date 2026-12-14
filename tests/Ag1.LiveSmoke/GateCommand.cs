namespace Ag1.LiveSmoke;

/// <summary>What the command line came to.</summary>
/// <param name="Mode">What to do.</param>
/// <param name="Settings">The settings, when they are valid.</param>
/// <param name="Refusal">Why the gate will not do it, when it will not.</param>
/// <param name="UsageError">Whether the refusal is about the command line's form.</param>
internal sealed record GateCommand(GateMode Mode, GateSettings? Settings, string? Refusal, bool UsageError = false);
