using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Packman.Services;
using Packman.ViewModels;
using Wpf.Ui.Controls;

namespace Packman;

public partial class MainWindow : FluentWindow
{
    private bool _closeConfirmed;
    private bool _closeRequested;

    public MainWindow()
    {
        var vm = new MainViewModel();
        DataContext = vm;
        InitializeComponent();
        WizardTestRail.DataContext = vm.RemoteTest;

        ApplicationsPage.AppOpened += app =>
        {
            AppDetailPage.Show(app);
            TrackRepublish(AppDetailPage.ViewModel);
            ShowOnly(AppDetailPage, "Applications / Detail");
        };
        ApplicationsPage.RepublishRequested += app =>
        {
            AppDetailPage.Show(app, republish: true);
            TrackRepublish(AppDetailPage.ViewModel);
            ShowOnly(AppDetailPage, "Applications / Detail");
        };
        ApplicationsPage.ConnectRequested += () => SettingsNavBtn.IsChecked = true;

        // A Catalog download becomes a new package, shown on Create.
        CatalogPage.ViewModel.Use = async (recipe, installer, file) =>
        {
            if (DataContext is not MainViewModel vm || !await vm.UseRecipeAsync(recipe, installer, file)) return false;
            CreatePackageNavBtn.IsChecked = true;
            return true;
        };

        // The standalone Upload page publishes on its own; the wizard stepper waits for it too.
        UploadIntunePage.ViewModel.Publish.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PublishRunViewModel.IsRunning) && DataContext is MainViewModel main)
                main.IsUploadPageRunning = UploadIntunePage.ViewModel.Publish.IsRunning;
        };

        AppDetailPage.BackRequested += () => ShowOnly(ApplicationsPage, "Applications");
        AppDetailPage.Deleted += () =>
        {
            ShowOnly(ApplicationsPage, "Applications");
            ErrorReporter.FireAndForget(() => ApplicationsPage.ViewModel.LoadAsync(force: true));
        };
        // The detail page stays open on the refreshed app; the list behind it is now stale.
        AppDetailPage.Updated += () =>
            ErrorReporter.FireAndForget(() => ApplicationsPage.ViewModel.LoadAsync(force: true));

        AdvancedPage.ConnectRequested += () => SettingsNavBtn.IsChecked = true;

        AppNavigation.Requested += Navigate;
        Closed += (_, _) =>
        {
            AppNavigation.Requested -= Navigate;
            // The popped-out console is not owned (it may sit on another screen), so it would
            // otherwise keep the app running after the main window closes.
            Views.Controls.ConsoleWindow.Dock();
        };

        // The title bar template builds the caption buttons without names.
        Loaded += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(() => NameCaptionButtons(TitleBarControl)));
    }

    private static void NameCaptionButtons(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TitleBarButton button)
            {
                var label = System.Windows.Automation.AutomationProperties.GetAutomationId(button) switch
                {
                    "TitleBarMinimizeButton" => "Minimize",
                    "TitleBarMaximizeButton" => "Maximize or restore",
                    "TitleBarCloseButton" => "Close",
                    _ => null,
                };
                if (label != null) System.Windows.Automation.AutomationProperties.SetName(button, label);
            }
            NameCaptionButtons(child);
        }
    }

    /// <summary>A republish on the detail page locks the wizard stepper like any other running job.</summary>
    private void TrackRepublish(ApplicationDetailViewModel? detail)
    {
        if (detail == null || DataContext is not MainViewModel main) return;
        detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ApplicationDetailViewModel.IsUpdating)) main.IsRepublishing = detail.IsUpdating;
        };
    }

    /// <summary>Every generate, publish or republish in flight, with how to stop it. Empty when idle.</summary>
    private List<(string Name, ICommand Cancel)> RunningJobs(MainViewModel vm)
    {
        var jobs = new List<(string, ICommand)>();
        if (vm.CreatePackage.IsGenerating) jobs.Add(("package generation", vm.CreatePackage.CancelCommand));
        if (vm.Upload.Publish.IsRunning) jobs.Add(("publish", vm.Upload.Publish.CancelCommand));
        if (UploadIntunePage.ViewModel.Publish.IsRunning) jobs.Add(("upload", UploadIntunePage.ViewModel.Publish.CancelCommand));
        if (AppDetailPage.ViewModel is { IsUpdating: true } detail) jobs.Add(("republish", detail.CancelUpdateCommand));
        // A remote test stopped by cancel removes its scheduled task; one abandoned by
        // closing leaves it running on the target.
        if (vm.RemoteTest.IsRunning) jobs.Add(("remote test", vm.RemoteTest.CancelCommand));
        if (RemoteTestPage.ViewModel.IsRunning) jobs.Add(("remote test", RemoteTestPage.ViewModel.CancelCommand));
        // An upgrade cannot be cancelled midway; closing waits for it, so no half-built
        // version folder is left to block the next attempt.
        if (vm.Upgrade.IsBusy) jobs.Add(("package upgrade", WaitForIt));
        return jobs;
    }

    private static readonly ICommand WaitForIt = new RelayCommand(() => { });

    /// <summary>How long closing waits for cancelled jobs before it closes anyway.</summary>
    private static readonly TimeSpan CloseWaitLimit = TimeSpan.FromMinutes(2);

    /// <summary>Page switches asked for from a rail, the title bar or another page.</summary>
    private void Navigate(string page)
    {
        switch (page)
        {
            case AppNavigation.Settings:
                SettingsNavBtn.IsChecked = true;
                SettingsPage.ShowAuthentication();
                break;
            case AppNavigation.SettingsPaths:
                SettingsNavBtn.IsChecked = true;
                SettingsPage.ShowNetworkPaths();
                break;
            case AppNavigation.SettingsDefaults:
                SettingsNavBtn.IsChecked = true;
                SettingsPage.ShowIntuneDefaults();
                break;
            case AppNavigation.SettingsTesting:
                SettingsNavBtn.IsChecked = true;
                SettingsPage.ShowTesting();
                break;
            case AppNavigation.Upload:
                UploadIntuneNavBtn.IsChecked = true;
                break;
            case AppNavigation.Applications:
                ApplicationsNavBtn.IsChecked = true;
                break;
        }
    }

    /// <summary>
    /// Asks before abandoning a running job, then lets the script editor save before the app closes.
    /// A failure here is reported and the close still goes ahead, rather than trapping the user.
    /// </summary>
    private void MainWindow_Closing(object sender, CancelEventArgs e)
    {
        if (_closeConfirmed || DataContext is not MainViewModel vm) return;

        var jobs = RunningJobs(vm);
        if (jobs.Count == 0 && !vm.Editor.HasUnsavedChanges) return;

        e.Cancel = true;
        if (_closeRequested) return;   // already stopping a job or asking about the editor

        if (jobs.Count > 0)
        {
            var names = string.Join(" and ", jobs.Select(j => j.Name).Distinct());
            if (!AppServices.Dialogs.Confirm(
                    $"The {names} {(jobs.Count == 1 ? "is" : "are")} still running. Closing now cancels {(jobs.Count == 1 ? "it" : "them")}.",
                    "Packman is busy", $"Cancel {names} and close", "Keep Packman open"))
                return;
            foreach (var job in jobs) job.Cancel.Execute(null);
        }

        _closeRequested = true;
        ErrorReporter.FireAndForget(async () =>
        {
            bool proceed;
            try
            {
                await Task.Yield();   // Close() below must not run inside this Closing event
                // Let the job clean up (a cancelled publish removes the half-built app) first,
                // but never hold the window open for good on a job that does not stop.
                var waitUntil = DateTime.UtcNow + CloseWaitLimit;
                while (RunningJobs(vm).Count > 0 && DateTime.UtcNow < waitUntil) await Task.Delay(250);
                proceed = await vm.Editor.PromptSaveAllAsync();
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex);
                proceed = true;
            }

            _closeRequested = false;
            if (!proceed) return;
            _closeConfirmed = true;
            Close();
        });
    }

    /// <summary>Shows one page and collapses the rest. Null-safe during load.</summary>
    private void ShowOnly(UIElement? page, string? screenTitle = null)
    {
        var opening = page is { Visibility: not Visibility.Visible };
        foreach (var p in new UIElement?[] { CreatePackagePage, RemoteTestPage, SettingsPage, UploadIntunePage, ApplicationsPage, AppDetailPage, CatalogPage, AdvancedPage })
            if (p != null) p.Visibility = ReferenceEquals(p, page) ? Visibility.Visible : Visibility.Collapsed;
        if (opening) Packman.Helpers.Motion.Enter(page!);

        if (DataContext is MainViewModel vm)
        {
            if (screenTitle != null) vm.ScreenTitle = screenTitle;
            // The pages whose PageFrame has HasConsole, i.e. the Activity panel.
            vm.SetActivePage(
                page != null && (ReferenceEquals(page, CreatePackagePage) || ReferenceEquals(page, UploadIntunePage) || ReferenceEquals(page, AppDetailPage)),
                ReferenceEquals(page, CreatePackagePage));
        }
    }

    /// <summary>Switches to the Upload to Intune page, for the wizard's cross-link.</summary>
    public void NavigateToUploadIntune() => UploadIntuneNavBtn.IsChecked = true;

    /// <summary>A tool covers the wizard, so returning here closes it.</summary>
    private void CreatePackageNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(CreatePackagePage, "Create package");
        (DataContext as MainViewModel)?.CloseToolCommand.Execute(null);
    }

    private void UploadIntuneNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(UploadIntunePage, "Upload to Intune");
        UploadIntunePage.Refresh();
    }

    private void ApplicationsNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(ApplicationsPage, "Applications");
        ApplicationsPage.Load();
    }

    private void CatalogNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(CatalogPage, "Catalog");
        CatalogPage.Load();
    }

    private void AdvancedNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(AdvancedPage, "Advanced");
        AdvancedPage.Refresh();
    }

    private void SettingsNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(SettingsPage, "Settings");
        // The gear turns a quarter as Settings opens, ending upright.
        if (Packman.Helpers.Motion.Enabled)
            SettingsGearTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-90, 0, TimeSpan.FromMilliseconds(420))
                { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
    }

    // ── Bottom menu bar pill ──
    // The highlight slides to the new page's item, stretching on the way and settling with a slight overshoot.

    private static readonly DependencyProperty PillLeftProperty = DependencyProperty.Register(
        "PillLeft", typeof(double), typeof(MainWindow), new PropertyMetadata(0.0, OnPillEdgeChanged));

    private static readonly DependencyProperty PillRightProperty = DependencyProperty.Register(
        "PillRight", typeof(double), typeof(MainWindow), new PropertyMetadata(0.0, OnPillEdgeChanged));

    private static void OnPillEdgeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var w = (MainWindow)d;
        var left = (double)w.GetValue(PillLeftProperty);
        w.MenuBarPillShift.X = left;
        w.MenuBarPill.Width = Math.Max(0, (double)w.GetValue(PillRightProperty) - left);
    }

    // Runs after layout, because the new item only gains its label width in the next pass.
    private void MenuBar_Checked(object sender, RoutedEventArgs e)
    {
        if (MenuBarItems.IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => MovePill(animate: true)));
    }

    private void MenuBarItems_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (MenuBarItems.IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => MovePill(animate: false)));
    }

    private void MovePill(bool animate)
    {
        var item = MenuBarItems.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(r => r.IsChecked == true);
        MenuBarPill.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        if (item == null) return;

        var left = item.TranslatePoint(new Point(0, 0), MenuBarItems).X;
        var right = left + item.ActualWidth;

        if (!animate || !Packman.Helpers.Motion.Enabled)
        {
            BeginAnimation(PillLeftProperty, null);
            BeginAnimation(PillRightProperty, null);
            SetValue(PillLeftProperty, left);
            SetValue(PillRightProperty, right);
            return;
        }

        var ease = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut };
        var fast = TimeSpan.FromMilliseconds(260);
        var slow = TimeSpan.FromMilliseconds(420);
        var movingRight = left > (double)GetValue(PillLeftProperty);
        BeginAnimation(PillLeftProperty, new DoubleAnimation(left, movingRight ? slow : fast) { EasingFunction = ease });
        BeginAnimation(PillRightProperty, new DoubleAnimation(right, movingRight ? fast : slow) { EasingFunction = ease });
    }

    // ── Left nav highlight ──
    // One highlight slides to the current item; its accent bar stretches while it travels.

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (NavHost.IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => MoveNavHighlight(animate: true)));
    }

    // Shown again, or Settings moved because the window height changed: place it without motion.
    private void NavHost_Relayout(object sender, EventArgs e)
    {
        if (NavHost.IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => MoveNavHighlight(animate: false)));
    }

    private void NavHost_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => NavHost_Relayout(sender, EventArgs.Empty);

    private void MoveNavHighlight(bool animate)
    {
        var item = new[] { CreatePackageNavBtn, UploadIntuneNavBtn, RemoteTestNavBtn, ApplicationsNavBtn, CatalogNavBtn, AdvancedNavBtn, SettingsNavBtn }
            .FirstOrDefault(r => r.IsChecked == true);
        NavHighlight.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        if (item == null) return;

        var y = item.TranslatePoint(new Point(0, 0), NavHost).Y;
        NavHighlight.Height = item.ActualHeight;

        if (!animate || !Packman.Helpers.Motion.Enabled)
        {
            NavHighlightShift.BeginAnimation(TranslateTransform.YProperty, null);
            NavHighlightShift.Y = y;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(320);
        NavHighlightShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(y, duration) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } });
        var stretch = new DoubleAnimationUsingKeyFrames { Duration = duration };
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(26, KeyTime.FromPercent(0.35)));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(16, KeyTime.FromPercent(1)));
        NavAccent.BeginAnimation(HeightProperty, stretch);
    }

    /// <summary>
    /// Separate from the wizard's tool of the same name: this one starts with no package,
    /// so the user picks one built earlier.
    /// </summary>
    private void RemoteTestNavBtn_Checked(object sender, RoutedEventArgs e)
    {
        ShowOnly(RemoteTestPage, "Remote test");
        RemoteTestPage.Refresh();
    }
}
