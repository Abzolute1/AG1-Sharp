using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// Real key presses, through <c>SendInput</c>, to the window that has the keyboard: the keyboard tests drive the app as a
/// person would (AC-6.03, "operable by keyboard alone").
/// </summary>
internal static class Keyboard
{
    /// <summary>On a disposable hosted desktop only, show the target before giving it real keys.</summary>
    public static async Task<DesktopApp> LaunchAsync(string dataDirectory, CancellationToken cancellationToken)
    {
        bool foreground = string.Equals(Environment.GetEnvironmentVariable("AG1S_VM_FOREGROUND"), "1", StringComparison.Ordinal);
        DesktopApp app = await DesktopApp.LaunchAsync(dataDirectory, unseen: !foreground, cancellationToken);
        if (foreground)
        {
            _ = UiNative.SetForegroundWindow(app.Window.CurrentNativeWindowHandle);
        }

        return app;
    }

    /// <summary>Never deliver real input to another program, even if a notification took the foreground.</summary>
    private static void CheckRecipient(DesktopApp app)
    {
        if (app.HasExited || UiNative.GetForegroundWindow() != app.Window.CurrentNativeWindowHandle ||
            app.Uia.Automation.GetFocusedElement() is not { } focused || focused.CurrentProcessId != app.Window.CurrentProcessId)
        {
            throw new InvalidOperationException("The test window lost keyboard focus. No keys were sent.");
        }
    }

    /// <summary>Presses and releases <paramref name="key"/>, with Shift or Control held when asked.</summary>
    /// <exception cref="InvalidOperationException">Windows did not take all the key events.</exception>
    public static unsafe void Press(DesktopApp app, VIRTUAL_KEY key, bool shift = false, bool control = false)
    {
        var events = new List<INPUT>();
        VIRTUAL_KEY[] held = [.. (shift ? [VIRTUAL_KEY.VK_SHIFT] : Array.Empty<VIRTUAL_KEY>()), .. (control ? [VIRTUAL_KEY.VK_CONTROL] : Array.Empty<VIRTUAL_KEY>())];
        events.AddRange(held.Select(static modifier => Key(modifier, up: false)));
        events.Add(Key(key, up: false));
        events.Add(Key(key, up: true));
        events.AddRange(held.Reverse().Select(static modifier => Key(modifier, up: true)));

        INPUT[] sent = [.. events];
        CheckRecipient(app);
        uint taken = UiNative.SendInput(sent, sizeof(INPUT));
        if (taken != sent.Length)
        {
            throw new InvalidOperationException($"SendInput took {taken} of {sent.Length} key events (error {Marshal.GetLastPInvokeError()}).");
        }
    }

    private static INPUT Key(VIRTUAL_KEY key, bool up)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        input.ki.wVk = key;
        input.ki.dwFlags = up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : default;
        return input;
    }
}
