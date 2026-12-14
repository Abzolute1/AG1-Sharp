namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// Where the keyboard goes in the app's small menus and its slider (v11, stage D), as pure rules the views follow: Up and Down move
/// one row and wrap, Home and End go to the ends; on the slider Left and Down lower one stop, Right and Up raise one, Home and End go
/// to the ends, and nothing wraps; 1 to 9 choose the menu's numbered rows. Keys are named as the platform names them.
/// </summary>
public static class KeySteps
{
    /// <summary>The row a menu's key moves to from <paramref name="current"/> among <paramref name="count"/>; null when the key does not move.</summary>
    public static int? MenuMove(int current, int count, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (count <= 0)
        {
            return null;
        }

        return key switch
        {
            "Down" => current < 0 ? 0 : (current + 1) % count,
            "Up" => current <= 0 ? count - 1 : current - 1,
            "Home" or "PageUp" => 0,
            "End" or "PageDown" => count - 1,
            _ => null,
        };
    }

    /// <summary>The stop a slider's key moves to from <paramref name="current"/> among <paramref name="count"/>; null when the key does not move it.</summary>
    public static int? SliderMove(int current, int count, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (count <= 0)
        {
            return null;
        }

        int moved = key switch
        {
            "Left" or "Down" or "PageDown" => current - 1,
            "Right" or "Up" or "PageUp" => current + 1,
            "Home" => 0,
            "End" => count - 1,
            _ => int.MinValue,
        };
        return moved == int.MinValue ? null : Math.Clamp(moved, 0, count - 1);
    }

    /// <summary>The numbered row, from 0, that a number key chooses: <c>Number1</c> or <c>NumberPad1</c> is the first; null for another key.</summary>
    public static int? Number(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        string digits = key.StartsWith("NumberPad", StringComparison.Ordinal) ? key["NumberPad".Length..] : key.StartsWith("Number", StringComparison.Ordinal) ? key["Number".Length..] : string.Empty;
        return digits.Length == 1 && digits[0] is >= '1' and <= '9' ? digits[0] - '1' : null;
    }

    /// <summary>
    /// The stop nearest to <paramref name="x"/> on a track whose first stop is at <paramref name="first"/> and last at
    /// <paramref name="last"/>, among <paramref name="count"/> evenly spaced stops.
    /// </summary>
    public static int NearestStop(double x, double first, double last, int count)
    {
        if (count <= 1 || last <= first)
        {
            return 0;
        }

        double step = (last - first) / (count - 1);
        return Math.Clamp((int)Math.Round((x - first) / step, MidpointRounding.AwayFromZero), 0, count - 1);
    }

    /// <summary>Where stop <paramref name="index"/> of <paramref name="count"/> lies between <paramref name="first"/> and <paramref name="last"/>.</summary>
    public static double StopAt(int index, int count, double first, double last) =>
        count <= 1 ? first : first + ((last - first) * index / (count - 1));
}
