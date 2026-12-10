using Packman.Services;
using System.Windows;
using System.Windows.Controls;

namespace Packman.Views.Controls;

public partial class ActivityToggleContent : UserControl
{
    public ActivityToggleContent()
    {
        InitializeComponent();
        Loaded += (_, _) => { ActivityLog.Shared.PropertyChanged += OnLogChanged; Refresh(); };
        Unloaded += (_, _) => ActivityLog.Shared.PropertyChanged -= OnLogChanged;
    }

    private void OnLogChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Dispatcher.Invoke(Refresh);

    private void Refresh()
    {
        Warnings.Visibility = ActivityLog.Shared.WarningCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        Errors.Visibility = ActivityLog.Shared.ErrorCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
