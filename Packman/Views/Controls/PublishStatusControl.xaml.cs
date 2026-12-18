using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Packman.Helpers;
using Packman.ViewModels;

namespace Packman.Views.Controls;

public partial class PublishStatusControl : UserControl
{
    public PublishStatusControl()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= Run_PropertyChanged;
            if (e.NewValue is INotifyPropertyChanged run) run.PropertyChanged += Run_PropertyChanged;
        };
    }

    // When a run ends the result rises in; a failed run also shakes it.
    private void Run_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PublishRunViewModel.IsComplete) || sender is not PublishRunViewModel { IsComplete: true } run) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!ResultCallout.IsVisible) return;
            Motion.Enter(ResultCallout);
            if (run.IsFailed) Motion.Shake(ResultCallout);
        }));
    }
}
