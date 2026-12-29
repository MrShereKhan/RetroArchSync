using Android.App;
using Android.Content;
using Android.Views;

namespace RetroArchSync;

// Turns gamepad buttons into the keys the menus already understand. The D-pad needs no mapping:
// Android sends it as arrow keys.
static class Gamepad
{
    // Returns null for a key that is not a gamepad button, and Keycode.Unknown for a button that must do nothing.
    // Without this Android guesses: Y presses the selected item and X deletes text.
    public static Keycode? Map(KeyEvent e) => e.KeyCode switch
    {
        Keycode.ButtonA or Keycode.ButtonC or Keycode.ButtonStart => Keycode.DpadCenter,
        Keycode.ButtonB => Keycode.Back,
        // 8BitDo M30 reports its face button C as R1 and Z as L1. Its shoulder buttons are L2 and R2.
        Keycode.ButtonR1 when IsM30(e) => Keycode.DpadCenter,
        Keycode.ButtonL1 when IsM30(e) => Keycode.Unknown,
        Keycode.ButtonL1 or Keycode.ButtonL2 => Keycode.PageUp,
        Keycode.ButtonR1 or Keycode.ButtonR2 => Keycode.PageDown,
        Keycode.ButtonX or Keycode.ButtonY or Keycode.ButtonZ or Keycode.ButtonSelect
            or Keycode.ButtonThumbl or Keycode.ButtonThumbr => Keycode.Unknown,
        _ => null
    };

    public static KeyEvent WithKey(KeyEvent e, Keycode key) => new(e.DownTime, e.EventTime, e.Action, key,
        e.RepeatCount, e.MetaState, e.DeviceId, (int)e.ScanCode, e.Flags, e.Source);

    // Arrow keys made from a D-pad or stick carry the fallback flag.
    public static bool IsSource(KeyEvent e) => (e.Flags & KeyEventFlags.Fallback) != 0
        || e.Device is { } device && (device.Sources & InputSourceType.Gamepad) == InputSourceType.Gamepad;

    // A held button must not press the next screen as well.
    public static bool IsHeldConfirm(KeyEvent e) => e.RepeatCount > 0
        && e.KeyCode is Keycode.DpadCenter or Keycode.Enter or Keycode.NumpadEnter;

    static bool IsM30(KeyEvent e) => e.Device?.Name?.Contains("M30", StringComparison.OrdinalIgnoreCase) == true;
}

// A dialog has its own window, so the activity does not see its keys.
sealed class GamepadDialog : Dialog
{
    public GamepadDialog(Context context, int theme) : base(context, theme) { }

    public override bool DispatchKeyEvent(KeyEvent e)
    {
        var mapped = Gamepad.Map(e);
        if (mapped == Keycode.Unknown) return true;
        if (mapped == Keycode.Back)
        {
            if (e.Action == KeyEventActions.Up && !e.IsCanceled) Cancel();
            return true;
        }
        var key = mapped is { } code ? Gamepad.WithKey(e, code) : e;
        if (Gamepad.IsHeldConfirm(key)) return true;
        return base.DispatchKeyEvent(key) || mapped != null;
    }
}
