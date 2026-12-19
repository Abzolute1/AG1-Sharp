namespace Ag1.Domain.Providers;

/// <summary>How much of the owner's request can be established before asking the chat model.</summary>
public enum ImagePurpose
{
    /// <summary>Leave this turn on the usual text path.</summary>
    Text,

    /// <summary>The chat model may decide whether to use its image capability.</summary>
    AskModel,

    /// <summary>A direct request for a new picture.</summary>
    Create,

    /// <summary>A change to a specific picture in the current conversation.</summary>
    Edit,
}
