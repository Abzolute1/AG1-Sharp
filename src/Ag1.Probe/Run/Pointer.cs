using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Ag1.Probe.Run;

/// <summary>
/// Moves the mouse pointer by a pixel. The probe harness, which runs as the user outside every tier, uses it to
/// give a hook something to hear; it always moves the pointer back. Nothing inside a tier calls this.
/// </summary>
internal static unsafe class Pointer
{
    /// <summary>Moves the pointer horizontally by <paramref name="pixels"/>; false when the system refused.</summary>
    public static bool MoveBy(int pixels)
    {
        INPUT input = default;
        input.type = INPUT_TYPE.INPUT_MOUSE;
        input.Anonymous.mi.dx = pixels;
        input.Anonymous.mi.dwFlags = MOUSE_EVENT_FLAGS.MOUSEEVENTF_MOVE;
        return PInvoke.SendInput(1, &input, sizeof(INPUT)) == 1;
    }
}
