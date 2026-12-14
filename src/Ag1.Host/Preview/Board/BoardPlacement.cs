namespace Ag1.Host.Preview.Board;

/// <summary>
/// Where a new mockup's frame goes (design spec P9.0b, plan revision 177): to the right of the frame that starts lowest on the board,
/// in the row it starts, past every frame it would crowd; a row that would grow wider than <see cref="RowWidth"/> ends, and the frame
/// starts a new row under everything. A frame that already has a place is never moved, and no new frame lands on another.
/// </summary>
internal static class BoardPlacement
{
    /// <summary>The space kept between two frames of a row placed by the board.</summary>
    public const double Gap = 96;

    /// <summary>
    /// The space kept between one row and the next: more than in a row, since each frame's label stands above it at a fixed size on
    /// screen, and a board fitted at a fifth of full size must still leave a clear line between a frame and the label of the row under it.
    /// </summary>
    public const double RowGap = 240;

    /// <summary>
    /// How wide a row grows before the next frame starts a new one: two desktop windows side by side, so that a board fitted into a pane
    /// about half the window wide still shows its mockups large enough to tell apart.
    /// </summary>
    public const double RowWidth = 3_000;

    /// <summary>
    /// The places of <paramref name="arriving"/>, in their order, beside <paramref name="placed"/> and each other: each with its own size,
    /// none crowding another.
    /// </summary>
    public static IReadOnlyList<BoardBox> Place(IReadOnlyList<BoardBox> placed, IReadOnlyList<(double Width, double Height)> arriving)
    {
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(arriving);
        var boxes = new List<BoardBox>(placed);
        var places = new List<BoardBox>(arriving.Count);
        foreach ((double width, double height) in arriving)
        {
            BoardBox box = Next(boxes, width, height);
            boxes.Add(box);
            places.Add(box);
        }

        return places;
    }

    private static BoardBox Next(List<BoardBox> boxes, double width, double height)
    {
        if (boxes.Count == 0)
        {
            return new BoardBox(0, 0, width, height);
        }

        // The frame that starts lowest, and of those the rightmost: the end of the last row.
        BoardBox last = boxes.MaxBy(static box => (box.Y, box.X));
        double left = boxes.Min(static box => box.X);
        var box = new BoardBox(last.Right + Gap, last.Y, width, height);
        for (int tries = 0; tries <= boxes.Count; tries++)
        {
            if (box.Right - left > RowWidth && box.X > left)
            {
                // Under everything: nothing can be crowded there.
                return new BoardBox(left, boxes.Max(static one => one.Bottom) + RowGap, width, height);
            }

            BoardBox? crowded = boxes.Where(one => box.Crowds(one, Gap)).Select(static one => (BoardBox?)one).MaxBy(static one => one!.Value.Right);
            if (crowded is not { } hit)
            {
                return box;
            }

            box = box with { X = hit.Right + Gap };
        }

        return new BoardBox(left, boxes.Max(static one => one.Bottom) + RowGap, width, height);
    }
}
