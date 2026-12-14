namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>A file attached to the message being written, shown above the input until it is sent or removed.</summary>
/// <param name="Name">Its file name, as the row shows it.</param>
/// <param name="FullPath">Where it is on this PC, for its tooltip.</param>
/// <param name="Sent">What <c>prompt.send</c> names it by: its path inside the session's folder, or its full path for a chat with no folder.</param>
public sealed record AttachedFile(string Name, string FullPath, string Sent)
{
    /// <summary>Whether it is an image, shown as a small picture before its name and sent to the model as an image (images of 2026-12-04).</summary>
    public bool IsImage { get; init; }

    /// <summary>
    /// The text the owner pasted, for a long paste kept as a document on the message (row D-P8-120); null for a file. It is sent inside the
    /// message as the owner's words, never as an attached file.
    /// </summary>
    public string? Pasted { get; init; }

    /// <summary>Whether it is a long paste rather than a file.</summary>
    public bool IsPasted => Pasted is not null;

    /// <summary>
    /// The version of a mockup of the session's board the message is about (2026-12-10); null for a file or a paste. It is sent as the
    /// message's first words, never as a file.
    /// </summary>
    public Preview.MockupReference? Mockup { get; init; }

    /// <summary>Whether it names a mockup the message is about rather than a file.</summary>
    public bool IsMockup => Mockup is not null;

    /// <summary>Its size in the quiet type beside its name ("240 lines"), or a mockup's title; empty for a file.</summary>
    public string Detail => Pasted is { } text ? PastedText.Size(text) : Mockup is { } mockup && !string.Equals(mockup.Title, mockup.Name, StringComparison.Ordinal) ? mockup.Title : string.Empty;

    /// <summary>What a screen reader says of its remove button.</summary>
    public string RemoveName => "Remove " + Name + " from the message";

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => IsImage ? "Image " + Name : IsPasted || (IsMockup && Detail.Length > 0) ? Name + ", " + Detail : Name;
}
