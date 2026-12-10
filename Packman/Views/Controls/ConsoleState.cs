using Packman.Services;
using Packman.ViewModels;
using System.Windows.Threading;

namespace Packman.Views.Controls;

/// <summary>
/// How the live console is shown, shared by every page's rail and the pop-out window so the
/// console keeps its height, filter and place as you move around the app.
/// </summary>
public sealed class ConsoleState : ObservableObject
{
    public const double MinHeight = 90;
    public const double DefaultHeight = 180;

    public static ConsoleState Shared { get; } = new();

    private ConsoleState()
    {
        // A warning or an error opens the Activity panel and keeps it open.
        ActivityLog.Shared.IssueAdded += _ =>
        {
            _closeLater.Stop();
            _openedForJob = false;
            IsOpen = true;
        };
        _closeLater.Tick += (_, _) =>
        {
            _closeLater.Stop();
            IsOpen = false;
        };
    }

    private readonly DispatcherTimer _closeLater = new() { Interval = TimeSpan.FromSeconds(1.6) };
    private bool _openedForJob;

    /// <summary>A job started: the panel opens for it unless the user already had it open.</summary>
    public void JobStarted()
    {
        _closeLater.Stop();
        _openedForJob = !IsOpen;
        IsOpen = true;
    }

    /// <summary>A job ended: a panel it opened closes shortly after a clean run.</summary>
    public void JobEnded()
    {
        if (_openedForJob && IsOpen) _closeLater.Start();
        _openedForJob = false;
    }

    private double _height = DefaultHeight;
    /// <summary>The docked console's height; dragged with the grip on its top edge.</summary>
    public double Height { get => _height; set => Set(ref _height, Math.Max(MinHeight, value)); }

    private bool _isOpen;
    /// <summary>The Activity panel is up over the bottom of the page body.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!value) _closeLater.Stop();
            Set(ref _isOpen, value);
        }
    }

    private bool _isPoppedOut;
    /// <summary>The console is in its own window; the rails show where it went.</summary>
    public bool IsPoppedOut { get => _isPoppedOut; set => Set(ref _isPoppedOut, value); }

    private bool _issuesOnly;
    /// <summary>Only warnings and errors are listed.</summary>
    public bool IssuesOnly { get => _issuesOnly; set => Set(ref _issuesOnly, value); }
}
