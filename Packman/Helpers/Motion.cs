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

    private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction In = new CubicEase { EasingMode = EasingMode.EaseIn };

    /// <summary>Fades an element in while it moves into place from <paramref name="rise"/> px below
    /// (or <paramref name="slide"/> px to the right).</summary>
    public static void Enter(UIElement element, double rise = 8, int ms = 220, double slide = 0)
    {
        if (!Enabled) return;
        var shift = Shift(element);
        var duration = TimeSpan.FromMilliseconds(ms);
        // FillBehavior.Stop hands the property back to its own value (opacity 1, offset 0) when done.
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = Out, FillBehavior = FillBehavior.Stop });
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(rise, 0, duration) { EasingFunction = Out, FillBehavior = FillBehavior.Stop });
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(slide, 0, duration) { EasingFunction = Out, FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Fades an element out while it drops a few px, then runs <paramref name="done"/>.</summary>
    public static void Exit(UIElement element, Action done, double drop = 4, int ms = 120)
    {
        if (!Enabled) { done(); return; }
        var duration = TimeSpan.FromMilliseconds(ms);
        var fade = new DoubleAnimation(0, duration) { EasingFunction = In };
        fade.Completed += (_, _) => done();
        Shift(element).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(drop, duration) { EasingFunction = In });
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Three decaying side-to-side swings, for something that failed.</summary>
    public static void Shake(UIElement element)
    {
        if (!Enabled) return;
        var swing = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420), FillBehavior = FillBehavior.Stop };
        double[] xs = { -8, 7, -5, 3, -1, 0 };
        for (var i = 0; i < xs.Length; i++)
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(xs[i], KeyTime.FromPercent((i + 1) / (double)xs.Length)));
        Shift(element).BeginAnimation(TranslateTransform.XProperty, swing);
    }

    private static TranslateTransform Shift(UIElement element)
    {
        if (element.RenderTransform is not TranslateTransform shift)
            element.RenderTransform = shift = new TranslateTransform();
        return shift;
    }
}
