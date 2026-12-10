using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Packman.Helpers;

/// <summary>
/// One underline that slides to the checked page tab. Set <c>IsEnabled</c> on a Grid whose first
/// child is the panel of PageTab radio buttons and whose last child is the underline element.
/// </summary>
public static class TabUnderline
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TabUnderline), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Grid host || e.NewValue is not true) return;
        host.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => Move(host, animate: true)));
        host.SizeChanged += (_, _) => Move(host, animate: false);
        host.IsVisibleChanged += (_, _) => Move(host, animate: false);
    }

    // After layout, because a tab's width can change when it turns bold.
    private static void Move(Grid host, bool animate) =>
        host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!host.IsVisible || host.Children.Count < 2) return;
            var tabs = (Panel)host.Children[0];
            var line = (FrameworkElement)host.Children[^1];
            var tab = tabs.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
            line.Visibility = tab == null ? Visibility.Collapsed : Visibility.Visible;
            if (tab == null) return;

            var at = tab.TranslatePoint(new Point(0, tab.ActualHeight - 1), host);
            if (line.RenderTransform is not TranslateTransform shift)
                line.RenderTransform = shift = new TranslateTransform();
            shift.Y = at.Y;

            if (!animate || !Motion.Enabled)
            {
                shift.BeginAnimation(TranslateTransform.XProperty, null);
                line.BeginAnimation(FrameworkElement.WidthProperty, null);
                shift.X = at.X;
                line.Width = tab.ActualWidth;
                return;
            }

            var duration = TimeSpan.FromMilliseconds(300);
            var ease = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut };
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(at.X, duration) { EasingFunction = ease });
            line.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(tab.ActualWidth, duration) { EasingFunction = ease });
        }));
}
