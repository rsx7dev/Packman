using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Packman.Helpers;

/// <summary>
/// Small UI motions shared by pages and controls. All of them stay off when Windows'
/// "Animation effects" setting is off.
/// </summary>
public static class Motion
{
    // Remote Desktop clears the animation flag to save bandwidth, not because the user asked
    // for less motion, so a remote session keeps the motion.
    public static bool Enabled => SystemParameters.ClientAreaAnimation || SystemParameters.IsRemoteSession;

    /// <summary>Fades an element in while it rises a few pixels into place.</summary>
    public static void Enter(UIElement element, double rise = 8, int ms = 220)
    {
        if (!Enabled) return;
        if (element.RenderTransform is not TranslateTransform shift)
            element.RenderTransform = shift = new TranslateTransform();

        var duration = TimeSpan.FromMilliseconds(ms);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        // FillBehavior.Stop hands the property back to its own value (opacity 1, offset 0) when done.
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(rise, 0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }
}
