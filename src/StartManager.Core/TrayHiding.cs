namespace StartManager.Core;

/// <summary>Why the main window would be hidden into the notification icon: the three checkboxes of the original's «Общие»
/// (chkHideOnClose, chkHideOnMinimizing, chkHideOnEsc).</summary>
public enum TrayHideReason
{
    /// <summary>«по кнопке закрытия окна»: the closing button hides the window and the program keeps working.</summary>
    Close,
    /// <summary>«при сворачивании окна»: a minimized window leaves the screen and the task bar.</summary>
    Minimize,
    /// <summary>«при нажатии клавиши Esc»: Escape on the main window, when nothing else owns the key.</summary>
    Escape
}

/// <summary>What the program knows when the event comes: the icon exists, the program is ending, a popup is open and the focus
/// is in a text field.</summary>
public readonly record struct TrayHideState(bool TrayAvailable, bool Exiting = false, bool PopupOpen = false,
    bool TextInputFocused = false);

/// <summary>
/// Whether the event hides the window instead of doing its usual work (reports/tray-20261210/plan.md, stage 3). The reason is the
/// user's setting of the same name. The icon has to exist: a hidden window without the icon cannot be brought back. An ending
/// program closes its window: an exit, an update, the end of the OS session and «Закрыть» after a launch must not hide it.
/// Escape belongs to an open popup (a list, a calendar, a menu) and to a text field first, exactly as before.
/// </summary>
public static class TrayHiding
{
    /// <summary>Whether the user asked the window to hide for this reason (the profile field of the same name).</summary>
    public static bool Enabled(Library profile, TrayHideReason reason) => reason switch
    {
        TrayHideReason.Close => profile.HideToTrayOnClose,
        TrayHideReason.Minimize => profile.HideToTrayOnMinimize,
        TrayHideReason.Escape => profile.HideToTrayOnEscape,
        _ => throw new ArgumentOutOfRangeException(nameof(reason))
    };

    public static bool ShouldHide(Library profile, TrayHideReason reason, TrayHideState state)
    {
        if (!Enabled(profile, reason) || !state.TrayAvailable || state.Exiting) return false;
        return reason != TrayHideReason.Escape || !(state.PopupOpen || state.TextInputFocused);
    }
}
