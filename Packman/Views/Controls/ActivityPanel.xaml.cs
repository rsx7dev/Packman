using Packman.Helpers;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Packman.Views.Controls;

/// <summary>
/// Slides the Activity panel up from under the footer when <see cref="ConsoleState.IsOpen"/>
/// turns on (0.22s ease-out) and back down when it turns off (0.16s ease-in).
/// </summary>
public partial class ActivityPanel : UserControl
{
    private static ConsoleState State => ConsoleState.Shared;

    public ActivityPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            State.PropertyChanged += OnStateChanged;
            Show(State.IsOpen, animate: false);
        };
        Unloaded += (_, _) => State.PropertyChanged -= OnStateChanged;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConsoleState.IsOpen)) Show(State.IsOpen, animate: IsVisible);
    }

    private void Show(bool open, bool animate)
    {
        if (!animate || !Motion.Enabled)
        {
            Shift.BeginAnimation(TranslateTransform.YProperty, null);
            Sheet.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (open)
        {
            Sheet.Visibility = Visibility.Visible;
            Sheet.UpdateLayout();
            Shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Sheet.ActualHeight + 8, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
        else
        {
            var down = new DoubleAnimation(Sheet.ActualHeight + 8, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            down.Completed += (_, _) =>
            {
                if (State.IsOpen) return;
                Sheet.Visibility = Visibility.Collapsed;
                Shift.BeginAnimation(TranslateTransform.YProperty, null);
            };
            Shift.BeginAnimation(TranslateTransform.YProperty, down);
        }
    }
}
