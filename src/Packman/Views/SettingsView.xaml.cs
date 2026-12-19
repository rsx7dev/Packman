using Packman.Services;
using Packman.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Packman.Views;

public partial class SettingsView : UserControl
{
    private readonly SettingsViewModel _vm;

    public SettingsView()
    {
        InitializeComponent();
        DataContext = _vm = new SettingsViewModel(AppServices.Settings, AppServices.Auth);

        // Any edit in the form (typing, a toggle or radio, a list pick, an Add or Remove button)
        // re-checks for unsaved changes once its binding has written the value back.
        SectionScroll.AddHandler(TextBoxBase.TextChangedEvent, new RoutedEventHandler(OnFormEdited), true);
        SectionScroll.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(OnFormEdited), true);
        SectionScroll.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(OnFormEdited), true);
        SectionScroll.AddHandler(Selector.SelectionChangedEvent, new RoutedEventHandler(OnFormEdited), true);
        SectionScroll.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnFormEdited), true);

        IsVisibleChanged += (_, e) => { if (IsLoaded && (bool)e.NewValue) _vm.LoadCertificatesFromStore(); };
    }

    private bool _recheckQueued;

    private void OnFormEdited(object sender, RoutedEventArgs e)
    {
        if (_recheckQueued) return;
        _recheckQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _recheckQueued = false;
            _vm.RecheckUnsavedChanges();
        });
    }

    /// <summary>Opens the Authentication section; the "Sign in" links land here.</summary>
    public void ShowAuthentication() => ShowTab(TabAuth);

    /// <summary>Opens Paths; "Change in Settings" beside the output share lands here.</summary>
    public void ShowNetworkPaths() => ShowTab(TabNetworkPaths);

    /// <summary>Opens Intune defaults, where the install and uninstall command lines are set.</summary>
    public void ShowIntuneDefaults() => ShowTab(TabIntuneDefaults);

    /// <summary>Opens Testing, where the Remote test method is chosen.</summary>
    public void ShowTesting() => ShowTab(TabRemoteTest);

    /// <summary>A tab holds several sections; a deep link lands on the first, at the top.</summary>
    private void ShowTab(RadioButton tab)
    {
        tab.IsChecked = true;
        SectionScroll.ScrollToTop();
    }
}
