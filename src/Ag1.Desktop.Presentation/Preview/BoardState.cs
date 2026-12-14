using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>Where everything lies now, which frame is selected, and which frames have loaded.</summary>
/// <param name="View">The pan and zoom.</param>
/// <param name="Selected">The selected mockup's file; null when none is.</param>
/// <param name="Frames">Every frame, in no order.</param>
public sealed record BoardState(BoardViewBody View, string? Selected, IReadOnlyList<BoardFrameState> Frames) : BoardMessage;
