using Microsoft.Extensions.Logging;

namespace Ag1.JournalTool;

/// <summary>
/// The tool's diagnostic messages, generated at compile time by the LoggerMessage source generator so that no
/// reflection or runtime formatting is needed under Native AOT.
/// </summary>
internal static partial class ToolLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Verifying the journal at {Directory}")]
    public static partial void Verifying(ILogger logger, string directory);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Verification finished: valid={Valid}, events={Events}")]
    public static partial void Verified(ILogger logger, bool valid, long events);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Self-test step: {Step}")]
    public static partial void SelfTestStep(ILogger logger, string step);

    [LoggerMessage(EventId = 4, Level = LogLevel.Error, Message = "The journal could not be read ({Code}): {Reason}")]
    public static partial void Unreadable(ILogger logger, string code, string reason);
}
