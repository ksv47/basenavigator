namespace StartManager.Core;

/// <summary>
/// A monitor as the settings remember it: the display name reported by the platform and the bounds in pixels.
/// The original keeps the choice of «Запускать на мониторе» in its own settings; here it is a profile field, so a
/// connected monitor is found again after a restart. The name may be empty (some X11 drivers): the bounds identify
/// the screen then.
/// </summary>
public sealed record MonitorChoice
{
    /// <summary>Longest display name kept; validation of a profile refuses a longer one.</summary>
    public const int MaxNameLength = 256;
    /// <summary>Largest believable width or height of a monitor in pixels.</summary>
    public const int MaxSize = 32768;
    /// <summary>Largest absolute coordinate; monitors left or above the primary have negative coordinates.</summary>
    public const int MaxCoordinate = 1_000_000;

    public string Name { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

/// <summary>Pure geometry of the saved monitor: which of the current screens it is and where the window goes.</summary>
public static class MonitorLayout
{
    /// <summary>
    /// Index of the saved monitor among <paramref name="screens"/>, or −1 when there is no saved choice or it is not
    /// connected now. A non-empty name wins over the bounds: a resolution change keeps the name, a renamed or
    /// unnamed screen with the same rectangle is found by the bounds.
    /// </summary>
    public static int Match(IReadOnlyList<MonitorChoice> screens, MonitorChoice? saved)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (saved is null) return -1;
        if (saved.Name.Length > 0)
            for (var i = 0; i < screens.Count; i++)
                if (screens[i] is { } screen && string.Equals(screen.Name, saved.Name, StringComparison.Ordinal))
                    return i;
        for (var i = 0; i < screens.Count; i++)
        {
            var screen = screens[i];
            if (screen is not null && screen.X == saved.X && screen.Y == saved.Y &&
                screen.Width == saved.Width && screen.Height == saved.Height)
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Top-left corner of a window of the given size centred in the working area. A window larger than the area keeps
    /// the area's top-left corner, as the existing fitting of windows does; the platform's own clamp follows.
    /// </summary>
    public static (int X, int Y) Center(int workX, int workY, int workWidth, int workHeight, int windowWidth, int windowHeight)
    {
        if (workWidth < 0 || workHeight < 0) throw new ArgumentOutOfRangeException(nameof(workWidth), "Рабочая область монитора не может быть отрицательной.");
        if (windowWidth < 0 || windowHeight < 0) throw new ArgumentOutOfRangeException(nameof(windowWidth), "Размер окна не может быть отрицательным.");
        var x = Math.Max(0, workWidth - windowWidth) / 2;
        var y = Math.Max(0, workHeight - windowHeight) / 2;
        var left = Math.Clamp((long)workX + x, int.MinValue, int.MaxValue);
        var top = Math.Clamp((long)workY + y, int.MinValue, int.MaxValue);
        return ((int)left, (int)top);
    }
}
