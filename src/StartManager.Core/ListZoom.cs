namespace StartManager.Core;

/// <summary>
/// The step of the list font zoom (Ctrl+wheel), as the original's <c>actFontZoomUp</c> / <c>actFontZoomDown</c>
/// (<c>_Unit207.pas:26372</c>, <c>:26278</c>): below 12 pt the size changes by 1, from 12 by 2; the original stops at
/// 8 and 22. The list profile allows 10–24 (<see cref="FontPreference.Validate"/>), so the lower zoom bound is 10 and a
/// size saved above 22 only decreases. The original's own keys Ctrl+Num+/− are not carried; the gesture is Ctrl+wheel.
/// </summary>
public static class ListZoom
{
    public const double Minimum = 10;
    public const double Maximum = 22;
    private const double StepBoundary = 12;

    /// <summary>The size after one notch: <paramref name="direction"/> above zero increases, below zero decreases.
    /// At a bound the size stays as it is, so the caller can tell a step from a refusal by comparing.</summary>
    public static double Next(double current, int direction)
    {
        if (direction == 0 || !double.IsFinite(current)) return current;
        var size = Math.Clamp(current, Minimum, 24);
        if (direction > 0)
            return size >= Maximum ? current : Math.Min(Maximum, size < StepBoundary ? size + 1 : size + 2);
        return size <= Minimum ? current : Math.Max(Minimum, size > StepBoundary ? size - 2 : size - 1);
    }
}
